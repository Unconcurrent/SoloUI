namespace SoloUI.Platform.X11;

internal sealed partial class X11Window
{
    private bool? _onAllDesktops;

    public ClientCaption? ClientCaption
    {
        get
        {
            var manager = Platform.Desktop.WindowManager;
            var actions = Capabilities.SystemMenu ? ClientCaptionActions.Menu : ClientCaptionActions.None;
            if (manager.HasSystemChrome && _allowedActions.HasFlag(AllowedWindowActions.Minimize))
            {
                actions |= ClientCaptionActions.Minimize;
            }
            if (_allowedActions.HasFlag(AllowedWindowActions.Maximize) &&
                manager.Supports("_NET_WM_STATE_MAXIMIZED_HORZ") && manager.Supports("_NET_WM_STATE_MAXIMIZED_VERT"))
            {
                actions |= ClientCaptionActions.Maximize;
            }
            var backdrop = Platform.Desktop.Backdrop;
            return new(Platform.CaptionStyle, actions, _onAllDesktops, backdrop.Compositing && HasAlphaVisual);
        }
    }

    public Result<PlatformException> ToggleAllDesktops()
    {
        var manager = Platform.Desktop.WindowManager;
        if (!Mapped || IsDisposed || ReadMembership() is not { } desktop)
        {
            return new(new PlatformException("This window cannot change desktops."));
        }

        uint? target = desktop == uint.MaxValue ? manager.ReadCurrentDesktop() : uint.MaxValue;
        return target is { } index && (index == uint.MaxValue || index < manager.DesktopCount)
            ? manager.SendRequest(Window, "_NET_WM_DESKTOP", index, 1)
            : new(new PlatformException("The current X11 desktop is unavailable."));
    }

    private void RefreshCaptionState(bool readActions)
    {
        var before = (_allowedActions, _onAllDesktops);
        ReadCaptionState(readActions);
        if (before != (_allowedActions, _onAllDesktops)) { Configure(Configuration, force: true); }
    }

    private void ReadCaptionState(bool readActions)
    {
        if (readActions && Mapped) { _allowedActions = ReadAllowedWindowActions(); }
        _onAllDesktops = Mapped && ReadMembership() is { } desktop ? desktop == uint.MaxValue : null;
    }

    private uint? ReadMembership()
    {
        var manager = Platform.Desktop.WindowManager;
        if (!manager.CanChangeDesktop || !_allowedActions.HasFlag(AllowedWindowActions.ChangeDesktop)) { return null; }
        uint? desktop = manager.ReadCardinal(Window, "_NET_WM_DESKTOP");
        return desktop is { } index && (index == uint.MaxValue || index < manager.DesktopCount) ? desktop : null;
    }
}
