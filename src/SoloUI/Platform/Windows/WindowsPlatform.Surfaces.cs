namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsPlatform
{
    private readonly Queue<nint> _retiredWindows = new();
    private readonly Dictionary<nint, int> _windowLoops = [];

    internal WindowsSurface? ActivationRecipient(nint handle) => _surfaces.GetValueOrDefault(handle);

    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events)
    {
        var parent = options.Owner as WindowsWindow;
        var surface = new WindowsWindow(this, events, parent, options);
        var size = surface.OuterSize(options.Size, parent?.Dpi ?? WindowsDpi.SystemDpi());
        const int useDefault = int.MinValue;
        var frame = WindowsWindow.StartupFrame(options, size);
        bool compose = options.Backdrop.OpacityPercent < 100 && WindowsWindow.CanCompositeBackdrop;
        var failure = Open(surface, compose ? WindowsBackdropPresentation.NoRedirectionBitmap : 0);
        if (failure is not null)
        {
            return new(failure);
        }

        if (!surface.InitializeBackdrop(compose))
        {
            // The redirection style is chosen when creating the HWND. This first window has not been shown.
            surface.Dispose();
            surface = new WindowsWindow(this, events, parent, options);
            failure = Open(surface, 0);
            if (failure is not null) { return new(failure); }
            _ = surface.InitializeBackdrop(false, transparencyUnavailable: true);
        }
        if (options.LaunchIdentity is { } identity) { WindowsTaskbar.SetIdentity(surface.Handle, identity); }
        surface.ConfigureDecorations();
        if (options.Icon is { } icon) { surface.SetIcon(icon); }
        surface.ApplyStartupPlacement(options.Size);
        return new Result<IPlatformWindow, PlatformException>(surface);

        PlatformException? Open(WindowsWindow target, uint extended) => CreateSurface(target, extended, options.Title, target.Style,
            frame?.X ?? useDefault, frame?.Y ?? useDefault, frame?.Width ?? size.Width, frame?.Height ?? size.Height);
    }

    public Result<IPlatformPopup, PlatformException> CreatePopup(
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events)
    {
        if (owner is not WindowsSurface parent || parent.Handle == 0)
        {
            return new(new PlatformException("The Windows popup owner has been retired."));
        }

        if (placement.GrabsInput && !HasOrigin(parent, origin))
        {
            return new(new PlatformException("The popup needs live Windows input from its owner."));
        }

        var surface = new WindowsPopup(this, events, parent, placement);
        const uint toolWindowNoActivate = 0x08000080;
        var position = parent.ScreenPoint(placement.Anchor.Location);
        var failure = CreateSurface(surface, toolWindowNoActivate, "", Win32.PopupStyle, position.X, position.Y, 1, 1);
        if (failure is not null)
        {
            return new(failure);
        }

        failure = surface.Show().Error;
        if (failure is not null)
        {
            surface.Dispose();
            return new(failure);
        }

        return new Result<IPlatformPopup, PlatformException>(surface);
    }

    private PlatformException? CreateSurface(
        WindowsSurface surface, uint extendedStyle, string title, uint style, int x, int y, int width, int height)
    {
        var window = Win32.CreateWindow(extendedStyle, _windowClassName, title, style, x, y, width, height,
            surface.Owner?.Handle ?? 0, 0, _instance, 0);
        if (window == 0)
        {
            return LastError("CreateWindowExW");
        }

        surface.Handle = window;
        _surfaces.Add(window, surface);
        surface.Created();
        surface.DisableInitialIme();
        if (surface.RegisterDragTarget() is { } failure)
        {
            surface.Dispose();
            return failure;
        }

        return null;
    }

    internal WindowsSurface? WheelTarget(Win32.Point screen)
    {
        if (!_surfaces.TryGetValue(Win32.WindowFromPoint(screen), out var surface) || !surface.Visible ||
            WheelIsOccluded(screen) || Win32.IsWindowEnabled(surface.Handle) == 0)
        {
            return null;
        }

        return surface;
    }

    private static bool WheelIsOccluded(Win32.Point screen)
    {
        // The desktop's top hit includes disabled windows in native Z order.
        var desktop = Win32.GetDesktopWindow();
        if (Win32.ScreenToClient(desktop, ref screen) == 0)
        {
            return true;
        }

        const uint skipInvisibleOrTransparent = 0x0005;
        var covering = Win32.ChildWindowFromPointEx(desktop, screen, skipInvisibleOrTransparent);
        return covering != 0 && covering != desktop && IsDisabledWheelOccluder(covering);
    }

    private static bool IsDisabledWheelOccluder(nint window) =>
        Win32.IsWindowEnabled(window) == 0 && Win32.IsIconic(window) == 0 &&
        (Win32.DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(uint)) < 0 || cloaked == 0); // DWMWA_CLOAKED

    internal void Destroy(WindowsSurface surface)
    {
        var handle = surface.Handle;
        if (_windowLoops.ContainsKey(handle))
        {
            _ = Win32.PostMessage(handle, 0x001f, 0, 0); // WM_CANCELMODE
        }

        if (surface is WindowsWindow window)
        {
            window.CancelStyledCaptionPress();
            window.ReleaseBackdrop();
            window.ReleaseIcon();
        }
        _surfaces.Remove(handle);
        surface.Handle = 0;
        if (_nativeLoopDepth == 0)
        {
            _ = Win32.DestroyWindow(handle);
        }
        else
        {
            _retiredWindows.Enqueue(handle);
        }
    }

    private void UpdateNativeWindowLoop(nint window, uint message)
    {
        var kind = message switch
        {
            0x0211 or 0x0212 => 1, // WM_ENTERMENULOOP / WM_EXITMENULOOP
            0x0231 or 0x0232 => 2, // WM_ENTERSIZEMOVE / WM_EXITSIZEMOVE
            _ => 0,
        };
        if (kind == 0)
        {
            return;
        }

        _windowLoops.TryGetValue(window, out var active);
        if (message is 0x0211 or 0x0231)
        {
            if ((active & kind) == 0)
            {
                _windowLoops[window] = active | kind;
                EnterNativeLoop();
            }
        }
        else if ((active & kind) != 0)
        {
            var remaining = active & ~kind;
            if (remaining == 0)
            {
                _windowLoops.Remove(window);
            }
            else
            {
                _windowLoops[window] = remaining;
            }

            LeaveNativeLoop();
        }
    }

    private void FlushRetiredWindows()
    {
        while (_retiredWindows.TryDequeue(out var handle))
        {
            _ = Win32.DestroyWindow(handle);
        }
    }

    internal void CancelOperations(WindowsSurface owner)
    {
        if (_activeOperation?.Owner == owner)
        {
            _activeOperation.CancelActive();
        }
    }
}
