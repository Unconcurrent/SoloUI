namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    private NativeCaptionButton _captionHovered, _captionPressed;
    private bool _trackingCaptionLeave;
    private int _styledCaptionBottom;

    private NativeCaptionButtons StyledCaptionButtons => _captionButtons.WithBandBottom(_styledCaptionBottom);

    private static NativeCaptionButton CaptionButtonFromHit(int hit) => hit switch
    {
        8 => NativeCaptionButton.Minimize,
        9 => NativeCaptionButton.Maximize,
        20 => NativeCaptionButton.Close,
        _ => NativeCaptionButton.None,
    };

    private static int CaptionButtonHit(NativeCaptionButton button) => button switch
    {
        NativeCaptionButton.Minimize => 8, // HTMINBUTTON
        NativeCaptionButton.Maximize => 9, // HTMAXBUTTON also admits Windows Snap Layouts.
        NativeCaptionButton.Close => 20, // HTCLOSE
        _ => 0,
    };

    private NativeCaptionButton CaptionButtonAt(Win32.Point point)
    {
        var buttons = StyledCaptionButtons;
        return buttons.Minimize.Contains(point.X, point.Y) ? NativeCaptionButton.Minimize :
            buttons.Maximize.Contains(point.X, point.Y) ? NativeCaptionButton.Maximize :
            buttons.Close.Contains(point.X, point.Y) ? NativeCaptionButton.Close : NativeCaptionButton.None;
    }

    private bool HandleStyledCaptionInput(uint message, nuint hit, nint coordinates)
    {
        if (!_styledCaption) { return false; }
        switch (message)
        {
            case 0x00a0 when HostsCaption: // WM_NCMOUSEMOVE
                HoverStyledCaption(CaptionButtonFromHit((int)hit));
                break;
            case 0x00a1 or 0x00a3 when HostsCaption: // WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK
                var button = CaptionButtonFromHit((int)hit);
                if (button == NativeCaptionButton.None) { break; }
                BeginStyledCaptionPress(button, UnpackPoint(coordinates));
                return true;
            case 0x0200 when _captionPressed != NativeCaptionButton.None: // WM_MOUSEMOVE during capture
                SetStyledCaptionInteraction(CaptionButtonAt(UnpackPoint(coordinates)), _captionPressed);
                return true;
            case 0x0202 when _captionPressed != NativeCaptionButton.None: // WM_LBUTTONUP during capture
                CompleteStyledCaptionPress(UnpackPoint(coordinates));
                return true;
            case 0x00a2 when _captionPressed != NativeCaptionButton.None: // A queued WM_NCLBUTTONUP still has screen coordinates.
                var point = UnpackPoint(coordinates);
                if (Win32.ScreenToClient(Handle, ref point) != 0) { CompleteStyledCaptionPress(point); }
                else { CancelStyledCaptionPress(); }
                return true;
            case 0x0200: // WM_MOUSEMOVE outside the nonclient area
            case 0x02a2: // WM_NCMOUSELEAVE
                _trackingCaptionLeave = false;
                SetStyledCaptionInteraction(NativeCaptionButton.None, _captionPressed);
                break;
            case 0x0215 when coordinates != Handle: // WM_CAPTURECHANGED, the new owner has capture
                if (_captionPressed != NativeCaptionButton.None)
                {
                    SetStyledCaptionInteraction(NativeCaptionButton.None, NativeCaptionButton.None);
                }
                break;
            case 0x0100 when hit == 0x1b && _captionPressed != NativeCaptionButton.None: // Escape
                CancelStyledCaptionPress();
                return true;
            case 0x001f: // WM_CANCELMODE
            case 0x0005: // WM_SIZE
            case 0x02e0: // WM_DPICHANGED
            case 0x0006 when (hit & 0xffff) == 0: // WM_ACTIVATE, WA_INACTIVE
            case 0x000a or 0x0018 when hit == 0: // WM_ENABLE or WM_SHOWWINDOW
                CancelStyledCaptionPress();
                break;
        }
        return false;
    }

    private void HoverStyledCaption(NativeCaptionButton button)
    {
        if (button != NativeCaptionButton.None && !_trackingCaptionLeave)
        {
            var track = new Win32.MouseTrack { Size = (uint)sizeof(Win32.MouseTrack), Window = Handle, Flags = 0x12 };
            _trackingCaptionLeave = Win32.TrackMouseEvent(ref track) != 0; // TME_NONCLIENT | TME_LEAVE.
        }
        SetStyledCaptionInteraction(button, _captionPressed);
    }

    private void BeginStyledCaptionPress(NativeCaptionButton button, Win32.Point screen)
    {
        var handle = Handle;
        // The delivered down is authoritative even when the hardware release is already queued.
        if (!AdmitsStyledCaptionPress(handle) || Win32.GetCapture() != 0 || Win32.WindowFromPoint(screen) != handle ||
            Win32.ScreenToClient(handle, ref screen) == 0 || CaptionButtonAt(screen) != button)
        {
            return;
        }

        _ = Win32.SetCapture(handle);
        if (Win32.GetCapture() != handle) { return; }
        SetStyledCaptionInteraction(button, button);
        if (!AdmitsStyledCaptionPress(handle)) { CancelStyledCaptionPress(); }
    }

    private bool AdmitsStyledCaptionPress(nint handle) => handle != 0 && Handle == handle && HostsCaption && Visible &&
        Win32.IsWindowEnabled(handle) != 0 && Win32.GetForegroundWindow() == handle;

    private void CompleteStyledCaptionPress(Win32.Point client)
    {
        var handle = Handle;
        var pressed = _captionPressed;
        var hovered = CaptionButtonAt(client);
        bool click = hovered == pressed && Win32.GetCapture() == handle && AdmitsStyledCaptionPress(handle);
        var state = ConfirmedState;
        var bounds = StyledCaptionButtons.Bounds(pressed);
        var command = pressed switch
        {
            NativeCaptionButton.Minimize => 0xf020u, // SC_MINIMIZE
            NativeCaptionButton.Maximize => state == WindowState.Maximized ? 0xf120u : 0xf030u, // SC_RESTORE or SC_MAXIMIZE
            _ => 0xf060u, // SC_CLOSE
        };
        SetStyledCaptionInteraction(hovered, NativeCaptionButton.None);
        if (Platform.ReleaseGestureCapture(ReleaseStyledCaptionCapture) && click && AdmitsStyledCaptionPress(handle) &&
            Win32.GetCapture() == 0 && state == ConfirmedState && bounds == StyledCaptionButtons.Bounds(pressed))
        {
            _ = Win32.SendMessage(handle, 0x0112, command, 0); // WM_SYSCOMMAND
        }
    }

    internal void CancelStyledCaptionPress()
    {
        bool hadPress = _captionPressed != NativeCaptionButton.None;
        SetStyledCaptionInteraction(NativeCaptionButton.None, NativeCaptionButton.None);
        if (hadPress) { _ = Platform.ReleaseGestureCapture(ReleaseStyledCaptionCapture); }
    }

    private void ReleaseStyledCaptionCapture()
    {
        if (Handle != 0 && Win32.GetCapture() == Handle) { _ = Win32.ReleaseCapture(); }
    }

    private void SetStyledCaptionInteraction(NativeCaptionButton hovered, NativeCaptionButton pressed)
    {
        if (hovered == _captionHovered && pressed == _captionPressed) { return; }
        _captionHovered = hovered;
        _captionPressed = pressed;
        if (Handle != 0) { QueueConfiguration(); }
    }
}
