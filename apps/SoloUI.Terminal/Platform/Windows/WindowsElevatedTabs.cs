using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed class WindowsElevatedTabs : IAsyncDisposable
{
    internal const string HostArgument = "--elevated-tab-host";
    private NamedPipeServerStream? _control;
    private Process? _helper;
    private string? _root;
    private bool _disposed;

    internal event Action? AvailabilityChanged;
    internal bool CanReuse
    {
        get
        {
            if (_helper is not { } helper || _control is not { IsConnected: true }) { return false; }
            try { return !helper.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    internal async Task<ElevatedTerminalHost> StartAsync(TerminalCommand command, string? directory, int columns, int rows,
        CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var owner = Process.GetCurrentProcess();
        uint session = checked((uint)owner.SessionId);
        var root = await EnsureHelperAsync(owner, session, cancellation).ConfigureAwait(false);
        var tab = Guid.NewGuid();
        var name = ElevatedTerminalHost.TabName(root, tab);
        var commands = WindowsElevationPipe.Listen(name, PipeDirection.InOut);
        NamedPipeServerStream? output = null;
        bool transferred = false;
        try
        {
            output = WindowsElevationPipe.Listen(name + "-o", PipeDirection.In);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var request = new ElevatedTabRequest(tab, command.Executable, command.Arguments.ToArray(), directory, columns, rows,
                command.PreferCompatibleReadLine);
            uint process = checked((uint)_helper!.Id);
            await SendLaunchAsync(request, deadline.Token).ConfigureAwait(false);
            await WindowsElevationPipe.AcceptAsync(commands, process, session, deadline.Token).ConfigureAwait(false);
            await WindowsElevationPipe.AcceptAsync(output, process, session, deadline.Token).ConfigureAwait(false);
            var response = await TerminalLaunchEndpoint.ReadPacket(commands,
                LaunchPackets.Default.ElevatedTabStart, deadline.Token).ConfigureAwait(false);
            if (response.Error is { } error) { throw new IOException(error); }
            transferred = true;
            return new ElevatedTerminalHost(commands, output, response.KeyboardFlagCeiling);
        }
        finally
        {
            if (!transferred)
            {
                await commands.DisposeAsync().ConfigureAwait(false);
                if (output is not null) { await output.DisposeAsync().ConfigureAwait(false); }
            }
        }
    }

    private async Task SendLaunchAsync(ElevatedTabRequest request, CancellationToken cancellation)
    {
        try
        {
            await TerminalLaunchEndpoint.WritePacket(_control!, request,
                LaunchPackets.Default.ElevatedTabRequest, cancellation).ConfigureAwait(false);
        }
        catch
        {
            // A partially written request cannot be resumed on this byte stream.
            await ResetAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<string> EnsureHelperAsync(Process owner, uint session, CancellationToken cancellation)
    {
        if (CanReuse) { return _root!; }
        await ResetAsync().ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();

        string root = Root(Guid.NewGuid());
        var server = WindowsElevationPipe.Listen(root, PipeDirection.InOut);
        Process? helper = null;
        bool transferred = false;
        try
        {
            string executable = Environment.ProcessPath ?? throw new IOException("The terminal executable is unavailable.");
            var start = new ProcessStartInfo(HelperImage(executable))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            }
            start.ArgumentList.Add(HostArgument);
            start.ArgumentList.Add(owner.Id.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(root);
            var launching = Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                return Process.Start(start) ?? throw new IOException("Windows returned no elevated process.");
            }, cancellation);
            try { helper = await launching.WaitAsync(cancellation).ConfigureAwait(false); }
            catch (Win32Exception failure) when (failure.NativeErrorCode == 1223)
            {
                throw new ElevationCanceledException();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                _ = ReleaseLateLaunchAsync(launching);
                throw;
            }

            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            handshake.CancelAfter(TimeSpan.FromSeconds(8));
            await WindowsElevationPipe.AcceptAsync(server, checked((uint)helper.Id), session, handshake.Token).ConfigureAwait(false);
            if (_disposed || helper.HasExited) { throw new IOException("The elevated terminal helper exited during connection."); }
            _root = root;
            _control = server;
            _helper = helper;
            transferred = true;
            helper.Exited += HelperExited;
            helper.EnableRaisingEvents = true;
            AvailabilityChanged?.Invoke();
            return root;
        }
        finally
        {
            if (!transferred)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                helper?.Dispose();
            }
        }
    }

    [SuppressMessage("Usage", "VSTHRD003", Justification = "The already-running OS consent call has no dispatcher dependency.")]
    private static async Task ReleaseLateLaunchAsync(Task<Process> launching)
    {
        try { using var helper = await launching.ConfigureAwait(false); }
        catch (Exception failure) when (failure is IOException or Win32Exception or InvalidOperationException or
            OperationCanceledException)
        {
        }
    }

    private void HelperExited(object? sender, EventArgs args)
    {
        try { AvailabilityChanged?.Invoke(); }
        catch (Exception error) when (error is not StackOverflowException)
        {
            TerminalFaults.ReportWorker(error, "elevation exit");
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await ResetAsync().ConfigureAwait(false);
    }

    private async ValueTask ResetAsync()
    {
        var helper = _helper;
        var control = _control;
        _control = null;
        _helper = null;
        _root = null;
        if (control is not null) { await control.DisposeAsync().ConfigureAwait(false); }
        if (helper is null) { return; }

        helper.Exited -= HelperExited;
        using (helper)
        {
            try { await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false); }
            catch (TimeoutException) { }
        }
        AvailabilityChanged?.Invoke();
    }

    private static string HelperImage(string origin)
    {
        if (!Path.GetFileName(origin).Equals("soloterm.exe", StringComparison.OrdinalIgnoreCase)) { return origin; }
        string gui = Path.Combine(Path.GetDirectoryName(origin)!, "SoloUI.Terminal.exe");
        return File.Exists(gui) ? gui : origin;
    }

    private static string Root(Guid key) => $"soloterm-elevated-{key:N}";

    internal static async Task<int> RunHelperAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length != 4 ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int ownerId) ||
            !long.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out long start) ||
            !ValidRoot(args[3]) || !WindowsElevationPipe.IsElevated())
        {
            return 2;
        }

        try
        {
            using var owner = Process.GetProcessById(ownerId);
            using var helper = Process.GetCurrentProcess();
            if (owner.HasExited || owner.StartTime.ToUniversalTime().Ticks != start || owner.SessionId != helper.SessionId ||
                owner.MainModule?.FileName is not { } origin ||
                !string.Equals(HelperImage(origin), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }

            uint session = checked((uint)owner.SessionId);
            using var control = await WindowsElevationPipe.ConnectAsync(args[3], PipeDirection.InOut,
                checked((uint)ownerId), session, CancellationToken.None).ConfigureAwait(false);
            await ServeAsync(control, args[3], checked((uint)ownerId), session).ConfigureAwait(false);
            return 0;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or Win32Exception or
            TimeoutException or InvalidOperationException or ArgumentException)
        {
            return 1;
        }
    }

    private static bool ValidRoot(string name) => name.StartsWith("soloterm-elevated-", StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan("soloterm-elevated-".Length), "N", out _);

    private static async Task ServeAsync(Stream control, string root, uint owner, uint session)
    {
        using var stop = new CancellationTokenSource();
        var tabs = new List<Task>();
        try
        {
            while (true)
            {
                var request = await TerminalLaunchEndpoint.ReadPacket(control, LaunchPackets.Default.ElevatedTabRequest,
                    stop.Token).ConfigureAwait(false);
                if (request.Tab == Guid.Empty || string.IsNullOrWhiteSpace(request.Executable) || request.Arguments is null ||
                    request.Arguments.Any(static value => value is null) || request.Columns is <= 0 or > short.MaxValue ||
                    request.Rows is <= 0 or > short.MaxValue ||
                    (request.Directory is { } directory && !Path.IsPathFullyQualified(directory)))
                {
                    break;
                }

                tabs.RemoveAll(static task => task.IsCompleted);
                tabs.Add(ElevatedTerminalHost.FinishAsync(ElevatedTerminalHost.RunTabAsync(root, request, owner, session, stop.Token)));
            }
        }
        catch (EndOfStreamException) { }
        catch (JsonException) { }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(tabs).ConfigureAwait(false);
        }
    }
}
