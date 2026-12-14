using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacServices(MacPlatform platform)
{
    private MacDesktopNotifications? _notifications;
    public IDesktopNotifications DesktopNotifications => _notifications ??= new MacDesktopNotifications(platform);
    internal void RetireNotifications() => _notifications?.Dispose();
    private readonly Queue<MacPanelRequest> _pendingPanels = new();
    private MacPanelRequest? _activePanel;

    public ValueTask<Result<IReadOnlyList<string>, Exception>> ShowOpenFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        if (owner is not MacWindow window)
        {
            return ValueTask.FromResult<Result<IReadOnlyList<string>, Exception>>(
                new(new PlatformException("The file panel owner is not an AppKit window.")));
        }
        var request = new OpenPanel(platform, window, options);
        _pendingPanels.Enqueue(request);
        return new(request.Completion.Task);
    }

    public ValueTask<Result<string, Exception>> ShowSaveFileDialogAsync(IPlatformWindow owner, FileDialogOptions options)
    {
        if (owner is not MacWindow window)
        {
            return ValueTask.FromResult<Result<string, Exception>>(
                new(new PlatformException("The file panel owner is not an AppKit window.")));
        }
        var request = new SavePanel(platform, window, options);
        _pendingPanels.Enqueue(request);
        return new(request.Completion.Task);
    }

    internal bool PumpPanels()
    {
        var previous = _activePanel?.Owner;
        bool finished = false;
        if (_activePanel is { CancellationRequested: true } cancelled)
        {
            _activePanel = null;
            cancelled.Cancel();
            finished = true;
        }
        else if (_activePanel is { HasResponse: true } active)
        {
            _activePanel = null;
            active.FinishResponse();
            finished = true;
        }
        while (_activePanel is null && _pendingPanels.TryDequeue(out var pending))
        {
            _activePanel = pending;
            if (pending.Begin()) { break; }
            _activePanel = null;
            finished = true;
        }
        if (previous != _activePanel?.Owner)
        {
            if (previous is not null) { platform.RefreshAccessibility(previous); }
            if (_activePanel?.Owner is { } owner) { platform.RefreshAccessibility(owner); }
        }
        return finished;
    }

    internal bool IsPanelBlocking(MacSurface surface) => _activePanel?.Owner == surface.TopLevel;

    internal void Retire(MacSurface owner)
    {
        if (_activePanel is { } active && active.Owner == owner)
        {
            _activePanel = null;
            active.Cancel();
        }
    }

    internal void RetireAllPanels()
    {
        var active = _activePanel;
        _activePanel = null;
        active?.Cancel();
        while (_pendingPanels.TryDequeue(out var pending)) { pending.Cancel(); }
    }

    private sealed class OpenPanel(MacPlatform platform, MacWindow owner, FileDialogOptions options)
        : MacPanelRequest(platform, owner, options, true)
    {
        internal TaskCompletionSource<Result<IReadOnlyList<string>, Exception>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Complete(Exception? failure)
        {
            if (failure is not null)
            {
                Completion.TrySetResult(new(failure));
                return;
            }
            nint urls = Get(NativePanel, Selector("URLs"));
            int count = checked((int)Get(urls, Selector("count")));
            var paths = new string[count];
            for (int index = 0; index < count; index++)
            {
                string? path = PathForUrl(Get(urls, Selector("objectAtIndex:"), (nuint)index));
                if (path is null)
                {
                    Completion.TrySetResult(new(new PlatformException("The AppKit open panel returned a non-file URL.")));
                    return;
                }
                paths[index] = path;
            }
            Completion.TrySetResult(count == 0 ? new(new PlatformException("The AppKit open panel returned no paths.")) : new(paths));
        }
    }

    private sealed class SavePanel(MacPlatform platform, MacWindow owner, FileDialogOptions options)
        : MacPanelRequest(platform, owner, options, false)
    {
        internal TaskCompletionSource<Result<string, Exception>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Complete(Exception? failure)
        {
            if (failure is not null)
            {
                Completion.TrySetResult(new(failure));
                return;
            }
            string? path = PathForUrl(Get(NativePanel, Selector("URL")));
            Completion.TrySetResult(path is null ? new(new PlatformException("The AppKit save panel returned no file path.")) : new(path));
        }
    }
}
