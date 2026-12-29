using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    private const uint _frameMask = 0x80cf0000;
    private const uint _visibleStyle = 0x10000000;
    private const uint _changeFrame = 0x0034; // SWP_FRAMECHANGED | SWP_NOZORDER | SWP_NOACTIVATE
    private WindowState _requested = options.StartMaximized ? WindowState.Maximized :
        options.StartMinimized ? WindowState.Minimized : WindowState.Normal;
    private bool _fullScreen;
    private bool _changingFrame;
    private NativeFrame _restore;

    public void RequestState(WindowState state)
    {
        if (_requested == state && ConfirmedState == state) { return; }
        _requested = state;
        if (Visible)
        {
            ApplyState(state);
        }
    }

    private void ApplyState(WindowState state)
    {
        CancelStyledCaptionPress();
        if (state == WindowState.FullScreen)
        {
            EnterFullScreen(Win32.MonitorFromWindow(Handle, 2));
        }
        else if (!_fullScreen || RestoreFrame())
        {
            _ = Win32.ShowWindow(Handle, ShowCommand(state));
        }

        QueueConfiguration();
    }

    protected override void DpiChanged(Win32.Rect suggested)
    {
        if (_changingFrame)
        {
            return;
        }

        if (_fullScreen)
        {
            EnterFullScreen(Win32.MonitorFromRect(in suggested, 2));
        }
        else
        {
            if (HostsCaption) { _ = ExtendCaptionFrame(true); }
            base.DpiChanged(suggested);
        }
    }

    private void EnterFullScreen(nint monitor)
    {
        var screen = Win32.GetMonitor(monitor).Monitor;
        if (screen.Width <= 0 || screen.Height <= 0)
        {
            return;
        }

        var previousState = ConfirmedState;
        if (previousState is WindowState.Maximized or WindowState.Minimized)
        {
            _ = Win32.ShowWindow(Handle, 9);
        }

        if (!ReadFrame(out var previous))
        {
            _ = Win32.ShowWindow(Handle, ShowCommand(previousState));
            return;
        }

        var next = new NativeFrame(Win32.PopupStyle | _visibleStyle, screen);
        if (_hostCaption) { _ = ExtendCaptionFrame(false); }
        if (!ApplyFrame(next, exactBounds: true))
        {
            RollBack(previous, _fullScreen);
            if (HostsCaption) { _ = ExtendCaptionFrame(true); }
            if (!_fullScreen)
            {
                _ = Win32.ShowWindow(Handle, ShowCommand(previousState));
            }

            return;
        }

        if (!_fullScreen)
        {
            _restore = previous;
        }

        _fullScreen = true;
    }

    private bool RestoreFrame()
    {
        if (!ReadFrame(out var previous))
        {
            return false;
        }

        if (ApplyFrame(_restore, exactBounds: false))
        {
            _fullScreen = false;
            if (HostsCaption) { _ = ExtendCaptionFrame(true); }
            return true;
        }

        RollBack(previous, wasFullScreen: true);
        return false;
    }

    private void RollBack(NativeFrame previous, bool wasFullScreen)
    {
        if (!ApplyFrame(previous, exactBounds: wasFullScreen))
        {
            Platform.ReportDisplayFailure(new PlatformException("Windows could not restore the window frame after a state change."));
        }
    }

    private bool ApplyFrame(NativeFrame frame, bool exactBounds)
    {
        _changingFrame = true;
        try
        {
            var currentStyle = (uint)Win32.GetWindowLongPtr(Handle, -16);
            if (currentStyle != frame.Style && Win32.SetWindowLongPtr(Handle, -16, unchecked((nint)frame.Style)) == 0 &&
                Marshal.GetLastPInvokeError() != 0)
            {
                return false;
            }

            var rc = frame.Bounds;
            if (Win32.SetWindowPos(Handle, 0, rc.Left, rc.Top, rc.Width, rc.Height, _changeFrame) == 0 ||
                !ReadFrame(out var applied) || (applied.Style & _frameMask) != (frame.Style & _frameMask))
            {
                return false;
            }

            return !exactBounds || BoundsEqual(applied.Bounds, rc);
        }
        finally
        {
            _changingFrame = false;
        }
    }

    private bool ReadFrame(out NativeFrame frame)
    {
        var style = (uint)Win32.GetWindowLongPtr(Handle, -16);
        var valid = Win32.GetWindowRect(Handle, out var bounds) != 0;
        frame = new(style, bounds);
        return valid && style != 0 && bounds.Width > 0 && bounds.Height > 0;
    }

    private static bool BoundsEqual(Win32.Rect first, Win32.Rect second) =>
        first.Left == second.Left && first.Top == second.Top && first.Right == second.Right && first.Bottom == second.Bottom;

    private static int ShowCommand(WindowState state) => state switch
    {
        WindowState.Minimized => 6,
        WindowState.Maximized => 3,
        _ => 9,
    };

    private static int StartupShowCommand(WindowState state, bool withoutActivation) => !withoutActivation ? ShowCommand(state) :
        state == WindowState.Minimized ? 7 : state == WindowState.Maximized ? 3 : 4;

    private readonly record struct NativeFrame(uint Style, Win32.Rect Bounds);
}
