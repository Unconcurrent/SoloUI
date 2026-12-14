using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SoloUI.Terminal;

internal interface IUpdateInstallation
{
    ReleaseTarget Target { get; }
    Version? InstalledVersion { get; }
    string CacheDirectory { get; }
    bool IsApplying { get; }
    Task PrepareExitAsync();
    void CancelExitPreparation();
    void ReleaseExitBoundary();
    Task VerifyAsync(string path, Version version, CancellationToken token);
    Task HandOffAsync(string path, Version version);
}

internal enum UpdatePhase { Idle, Checking, Downloading, Ready, Applying, Busy, Current, Unavailable, Failed }
internal sealed record UpdateState(UpdatePhase Phase, Version? Version = null, string? Error = null);

// One owner spans discovery, verification, the optional dialog and normal application retirement.
internal sealed class ApplicationUpdates(StableReleaseFeed feed, IUpdateInstallation installation, TimeProvider? clock = null) : IDisposable
{
    private static readonly HttpClient _transport = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _operation = new(1, 1);
    private readonly UpdateStage _stage = new(installation);
    private readonly object _lifetime = new();
    private Task _automatic = Task.CompletedTask;
    private Task _checking = Task.CompletedTask;
    private bool _retiring;
    private bool _activationDeferred;
    private volatile UpdateState _state = new(UpdatePhase.Idle);
    internal static ApplicationUpdates? Current { get; private set; }
    internal UpdateState State => _state;
    internal bool DialogOpen { get; set; }
    internal Func<bool>? KeepsRunningWithoutWindows { get; set; }
    internal void ContinueRunning()
    {
        installation.CancelExitPreparation();
        _activationDeferred = false;
    }
    internal event Action? Changed;

    internal static ApplicationUpdates? Start()
    {
        try
        {
            IUpdateInstallation? installed = OperatingSystem.IsWindows() ? Platform.Windows.WindowsUpdates.TryCreate()
                : OperatingSystem.IsLinux() ? LinuxUpdates.TryCreate()
                : OperatingSystem.IsMacOS() ? Platform.MacOS.MacUpdates.TryCreate() : null;
            return installed is null ? null : Start(new(_transport, StableReleaseFeed.OfficialOrigin), installed);
        }
        catch (Exception failure) when (IsFailure(failure))
        {
            System.Diagnostics.Trace.WriteLine($"SoloTerm updates unavailable: {failure.Message}");
            return null;
        }
    }

    internal static ApplicationUpdates Start(StableReleaseFeed feed, IUpdateInstallation installation)
    {
        var updates = new ApplicationUpdates(feed, installation);
        Current = updates;
        return updates;
    }

    internal void StartAutomatic()
    {
        if (!_automatic.IsCompleted || _stop.IsCancellationRequested) { return; }
        _automatic = Task.Run(async () =>
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    await CheckAsync(_stop.Token).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromMinutes(15), clock ?? TimeProvider.System, _stop.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        });
    }

    internal Task CheckAsync(CancellationToken token)
    {
        lock (_lifetime)
        {
            if (_retiring) { return Task.CompletedTask; }
            // Enter the owner even for an already-cancelled request so retirement observes normal cleanup.
            if (_checking.IsCompleted) { _checking = Task.Run(() => CheckCoreAsync(token), CancellationToken.None); }
            return _checking;
        }
    }

    private async Task CheckCoreAsync(CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
        try { await _operation.WaitAsync(lifetime.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        try
        {
            lifetime.CancelAfter(TimeSpan.FromMinutes(5));
            if (installation.InstalledVersion is not { } current)
            {
                Set(new(UpdatePhase.Unavailable));
                return;
            }
            using var writer = AcquirePreparationWriter();
            if (writer is null) { return; }
            if (installation.IsApplying) { Set(new(UpdatePhase.Applying, _stage.Version)); return; }
            Set(new(UpdatePhase.Checking));
            try { await _stage.RestoreAsync(current, lifetime.Token).ConfigureAwait(false); }
            catch (Exception failure) when (failure is not OperationCanceledException && IsFailure(failure))
            {
                _stage.Clear();
            }
            if (installation.IsApplying) { Set(new(UpdatePhase.Applying, _stage.Version)); return; }
            var offered = await feed.FindReleaseAsync(installation.Target, lifetime.Token).ConfigureAwait(false);
            if (offered is null || offered.Version <= current || offered.Version <= _stage.Version)
            {
                Set(_stage.Version is { } staged ? new(UpdatePhase.Ready, staged) : new(UpdatePhase.Current, current));
                return;
            }
            Set(new(UpdatePhase.Downloading, offered.Version));
            await _stage.DownloadAsync(feed, offered, lifetime.Token).ConfigureAwait(false);
            Set(new(UpdatePhase.Ready, offered.Version));
        }
        catch (Exception failure) when (IsFailure(failure))
        {
            Set(_stage.Version is { } staged ? new(UpdatePhase.Ready, staged) : new(UpdatePhase.Failed, Error: failure.Message));
        }
        finally { _operation.Release(); }
    }

    [SuppressMessage("Usage", "VSTHRD003", Justification = "The preceding owner task runs off the dispatcher.")]
    internal Task CancelAsync(Version displayed)
    {
        lock (_lifetime)
        {
            if (_retiring) { return Task.CompletedTask; }
            Task preceding = _checking;
            _checking = Task.Run(async () =>
            {
                await preceding.ConfigureAwait(false);
                await CancelCoreAsync(displayed).ConfigureAwait(false);
            }, CancellationToken.None);
            return _checking;
        }
    }

    private async Task CancelCoreAsync(Version displayed)
    {
        try
        {
            using var writer = AcquirePreparationWriter();
            if (writer is null) { return; }
            if (installation.IsApplying) { Set(new(UpdatePhase.Applying, displayed)); return; }
            if (_stage.Clear(displayed)) { Set(new(UpdatePhase.Idle)); }
            else if (installation.InstalledVersion is { } current)
            {
                await _stage.RestoreAsync(current, _stop.Token).ConfigureAwait(false);
                Set(_stage.Version is { } staged ? new(UpdatePhase.Ready, staged) : new(UpdatePhase.Current, current));
            }
        }
        catch (Exception failure) when (IsFailure(failure))
        {
            Set(installation.IsApplying ? new(UpdatePhase.Applying, displayed)
                : new(UpdatePhase.Busy, displayed));
            System.Diagnostics.Trace.WriteLine($"SoloTerm update cancellation deferred: {failure.Message}");
        }
    }

    private FileStream? AcquirePreparationWriter()
    {
        // The installer's immutable claim is readable even while it owns the stage writer.
        if (installation.IsApplying) { Set(new(UpdatePhase.Applying, _stage.Version)); return null; }
        try { return _stage.AcquireWriter(); }
        catch (IOException)
        {
            Set(installation.IsApplying ? new(UpdatePhase.Applying, _stage.Version)
                : new(UpdatePhase.Busy, _stage.Version));
            return null;
        }
    }

    internal async ValueTask PrepareWindowExitAsync()
    {
        try
        {
            if (KeepsRunningWithoutWindows?.Invoke() == true || installation.InstalledVersion is null) { return; }
            await installation.PrepareExitAsync().ConfigureAwait(false);
            _activationDeferred = false;
        }
        catch (Exception failure) when (IsFailure(failure))
        {
            _activationDeferred = true;
            System.Diagnostics.Trace.WriteLine($"SoloTerm update deferred: {failure.Message}");
        }
    }

    [SuppressMessage("Usage", "VSTHRD002", Justification = "The UI has retired; observe cancellation before handing off the held stage.")]
    internal void Retire(bool normalExit)
    {
        Task checking;
        lock (_lifetime) { _retiring = true; checking = _checking; }
        _stop.Cancel();
        _automatic.GetAwaiter().GetResult();
        checking.GetAwaiter().GetResult();
        _operation.Wait();
        try
        {
            if (normalExit && !_activationDeferred && installation.InstalledVersion is { } current)
            {
                installation.PrepareExitAsync().GetAwaiter().GetResult();
                using var writer = _stage.AcquireWriter();
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                _stage.RestoreAsync(current, deadline.Token).GetAwaiter().GetResult();
                if (_stage.Version is { } staged && staged > current)
                {
                    _stage.HandOffAsync().GetAwaiter().GetResult();
                }
            }
        }
        catch (Exception failure) when (IsFailure(failure))
        {
            // Keep the verified stage for the next normal restart, without interrupting the user's work.
            System.Diagnostics.Trace.WriteLine($"SoloTerm update deferred: {failure.Message}");
        }
        finally { _operation.Release(); }
    }

    private void Set(UpdateState state)
    {
        _state = state;
        Changed?.Invoke();
    }

    internal static bool IsFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        HttpRequestException or JsonException or OperationCanceledException or Win32Exception or
        System.Security.Cryptography.CryptographicException or NotSupportedException or System.Xml.XmlException;

    public void Dispose()
    {
        Retire(normalExit: false);
        _stage.Dispose();
        _stop.Dispose();
        _operation.Dispose();
        installation.ReleaseExitBoundary();
        if (ReferenceEquals(Current, this)) { Current = null; }
    }
}
