using System.Drawing;
using System.Runtime.InteropServices;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    private bool _hostCaption;
    private bool _styledCaption;
    private bool? _darkCaption;
    private bool _captionPointerMoving;
    private Rectangle _captionDrag;
    private Rectangle _captionBlankContent;
    private Rectangle _captionGlass;
    private NativeCaptionButtons _captionButtons;
    private Thickness _captionInsets;
    private Rectangle _captionSystemIcon;
    private nint _smallIcon, _largeIcon;
    private const uint _setIconMessage = 0x0080;

    public void SetCaptionDark(bool dark)
    {
        if (_darkCaption == dark) { return; }
        _darkCaption = dark;
        const uint useImmersiveDarkMode = 20;
        int enabled = dark ? 1 : 0;
        if (Win32.DwmSetWindowIntAttribute(Handle, useImmersiveDarkMode, in enabled, sizeof(int)) >= 0 &&
            Visible && SystemTitleBar)
        {
            // DWM can cache its palette across a theme change. Refresh the nonclient drawing using the real final activation.
            const uint ncActivate = 0x0086;
            nuint active = Win32.GetForegroundWindow() == Handle ? 1u : 0u;
            _ = Win32.SendMessage(Handle, ncActivate, 1u - active, 0);
            _ = Win32.SendMessage(Handle, ncActivate, active, 0);
        }
    }

    public void SetIcon(Icon? icon)
    {
        int small = Math.Clamp(Win32.GetSystemMetricsForDpi(49, Dpi), 16, 256);
        int large = Math.Clamp(Win32.GetSystemMetricsForDpi(11, Dpi), 16, 256);
        nint replacementSmall = icon is null ? 0 : WindowsIcon.Create(icon, small);
        nint replacementLarge = icon is null ? 0 : WindowsIcon.Create(icon, large);
        _ = Win32.SendMessage(Handle, _setIconMessage, 0, replacementSmall);
        _ = Win32.SendMessage(Handle, _setIconMessage, 1, replacementLarge);
        if (_smallIcon != 0) { _ = WindowsIcon.Destroy(_smallIcon); }
        if (_largeIcon != 0) { _ = WindowsIcon.Destroy(_largeIcon); }
        _smallIcon = replacementSmall;
        _largeIcon = replacementLarge;
    }

    internal void ReleaseIcon()
    {
        if (_smallIcon != 0 || _largeIcon != 0) { SetIcon(null); }
    }

    protected override Rectangle TransparentCaption => HostsCaption && !_styledCaption ? _captionGlass : Rectangle.Empty;

    private bool HostsCaption => _hostCaption && !_fullScreen;
    private bool UsesFullClient => _hostCaption && ((uint)Win32.GetWindowLongPtr(Handle, -16) & Win32.PopupStyle) == 0;

    private bool TryEnableCaption()
    {
        if (!options.HostCaption || !WindowsDpi.HasThreadContext ||
            Win32.DwmIsCompositionEnabled(out int enabled) < 0 || enabled == 0)
        {
            return false;
        }

        if (options.PaintHostedCaptionButtons)
        {
            if (!ReadFrame(out var original)) { return false; }
            // WS_CAPTION places DWM artwork behind translucent client pixels. Keep the resize and system-command styles.
            var styled = original with { Style = original.Style & ~_captionStyle };
            // The frame change synchronously asks for its client rectangle. Use the selected mode during that call.
            _hostCaption = _styledCaption = true;
            if (ApplyFrame(styled, exactBounds: false) && ExtendCaptionFrame(false)) { return true; }
            _hostCaption = _styledCaption = false;
            // Restore the complete system caption instead of cutting a glass hole in an application-painted caption.
            RollBack(original, wasFullScreen: false);
            return false;
        }

        if (!ExtendCaptionFrame(true)) { return false; }
        _hostCaption = true;
        if (Win32.SetWindowPos(Handle, 0, 0, 0, 0, 0, _changeFrame | 0x13) != 0)
        {
            return true;
        }

        _hostCaption = false;
        _ = ExtendCaptionFrame(false);
        return false;
    }

    private bool ExtendCaptionFrame(bool extend)
    {
        // The extended glass layer can itself be opaque behind a translucent styled band.
        extend &= !_styledCaption;
        var edge = extend ? ResizeThickness() : Size.Empty;
        var margins = new Win32.FrameMargins
        {
            Left = edge.Width,
            Right = edge.Width,
            Top = extend ? Pixel(36, Scale) : 0,
            Bottom = edge.Height,
        };
        return Win32.DwmExtendFrameIntoClientArea(Handle, in margins) >= 0;
    }

    private int HostedRightReservation(uint dpi) => _styledCaption && !options.Resizable ? 0 :
        Win32.GetSystemMetricsForDpi(32, dpi) + Win32.GetSystemMetricsForDpi(92, dpi);

    private int RestoredPaintedResizeLane() => _styledCaption && ConfirmedState == WindowState.Normal
        ? HostedRightReservation(Dpi) : 0;

    private void ArrangeHostedClient(Win32.Rect* client)
    {
        // DWM still owns the extended glass edge in an unstyled showing. A styled client paints its resize lane.
        if (!_styledCaption && Win32.IsZoomed(Handle) == 0)
        {
            client->Right = Math.Max(client->Left, client->Right - HostedRightReservation(Dpi));
        }
    }

    private Size ResizeThickness()
    {
        int padding = Win32.GetSystemMetricsForDpi(92, Dpi); // SM_CXPADDEDBORDER
        return new(Win32.GetSystemMetricsForDpi(32, Dpi) + padding,
            Win32.GetSystemMetricsForDpi(33, Dpi) + padding); // SM_CXSIZEFRAME, SM_CYSIZEFRAME
    }

    protected override NativeCaptionLayout ReadNativeCaption(in Win32.Rect client)
    {
        if (!HostsCaption) { return default; }
        float paintedResizeLane = RestoredPaintedResizeLane() / Scale;
        if (ConfirmedState != WindowState.Maximized)
        {
            _captionInsets = new(0, 0, Math.Min(client.Width / Scale, paintedResizeLane), 0);
        }
        else if (Win32.GetWindowRect(Handle, out var frame) != 0)
        {
            var work = Win32.GetMonitor(Win32.MonitorFromWindow(Handle, 2)).Work;
            if (work.Width > 0 && work.Height > 0)
            {
                _captionInsets = new(Math.Max(0, work.Left - frame.Left) / Scale,
                    Math.Max(0, work.Top - frame.Top) / Scale, Math.Max(0, frame.Right - work.Right) / Scale,
                    Math.Max(0, frame.Bottom - work.Bottom) / Scale);
            }
        }

        int top = Pixel(_captionInsets.Top, Scale);
        int right = Pixel(_captionInsets.Right, Scale);
        var resize = ResizeThickness();
        float leading = Math.Max(0, resize.Width / Scale - _captionInsets.Left);
        if (_styledCaption)
        {
            _captionButtons = ArrangeStyledCaption(client, top, right, resize.Height);
            return new(_captionInsets, leading, (_captionButtons.Close.Right - _captionButtons.Minimize.Left) / Scale,
                _captionButtons.Minimize.Height / Scale)
            {
                Buttons = _captionButtons,
                RightPaintOutset = paintedResizeLane,
            };
        }

        if (Visible && Win32.DwmGetWindowRectAttribute(Handle, 5, out var buttons, sizeof(Win32.Rect)) >= 0 &&
            buttons.Left >= 0 && buttons.Left < client.Right && buttons.Right > buttons.Left &&
            buttons.Top >= 0 && buttons.Top < buttons.Bottom && buttons.Bottom <= client.Bottom)
        {
            _captionGlass = Rectangle.FromLTRB(buttons.Left, buttons.Top, Math.Min(client.Right, buttons.Right + 1), buttons.Bottom);
            _captionClientRight = client.Right;
            return new(_captionInsets, leading, Math.Max(0, client.Right - right - buttons.Left + 1) / Scale,
                Math.Max(0, buttons.Bottom - top) / Scale);
        }
        if (!_captionGlass.IsEmpty)
        {
            // A refused read does not erase the last native opening. Reanchor it to the new client edge.
            int delta = client.Right - _captionClientRight;
            _captionGlass.Offset(delta, 0);
            _captionClientRight = client.Right;
            return new(_captionInsets, leading, Math.Max(0, client.Right - right - _captionGlass.Left + 1) / Scale,
                Math.Max(0, _captionGlass.Bottom - top) / Scale);
        }
        return new(_captionInsets, leading, 160, 32);
    }

    private int _captionClientRight;

    private nint ConstrainStyledMaximize(nint parameter)
    {
        var result = base.Dispatch(0x0046, 0, parameter);
        ref var position = ref *(Win32.WindowPos*)parameter;
        const uint keepGeometry = Win32.WindowPos.NoMove | Win32.WindowPos.NoSize;
        uint keep = position.Flags & keepGeometry;
        if (keep == keepGeometry) { return result; }

        nint monitor;
        if (keep == Win32.WindowPos.NoMove)
        {
            monitor = Win32.MonitorFromWindow(Handle, 2);
        }
        else
        {
            var extent = new Size(position.Width, position.Height);
            if (keep == Win32.WindowPos.NoSize)
            {
                if (Win32.GetWindowRect(Handle, out var current) == 0) { return result; }
                extent = new(current.Width, current.Height);
            }
            var proposed = new Win32.Rect
            {
                Left = position.X,
                Top = position.Y,
                Right = position.X + extent.Width,
                Bottom = position.Y + extent.Height,
            };
            monitor = Win32.MonitorFromRect(in proposed, 2);
        }
        var work = Win32.GetMonitor(monitor).Work;
        FitStyledMaximizedPosition(ref position, in work);
        return result;
    }

    internal static void FitStyledMaximizedPosition(ref Win32.WindowPos position, in Win32.Rect work)
    {
        if (work.Width <= 0 || work.Height <= 0) { return; }

        // The styled frame is entirely client-painted, so its outer pixels must stay inside the work area.
        position.X = work.Left;
        position.Y = work.Top;
        position.Width = work.Width;
        position.Height = work.Height;
        position.Flags &= ~(Win32.WindowPos.NoMove | Win32.WindowPos.NoSize);
    }

    private NativeCaptionButtons ArrangeStyledCaption(in Win32.Rect client, int top, int right, int resizeTop)
    {
        int end = Math.Max(0, client.Right - right);
        int width = Math.Min(end / 3, Pixel(Controls.TitleBar.CaptionButtonWidth, Scale));
        int height = Math.Clamp(Win32.GetSystemMetricsForDpi(31, Dpi) + resizeTop - top, 0, Math.Max(0, client.Bottom - top));
        return new(new Rectangle(end - 3 * width, top, width, height),
            new Rectangle(end - 2 * width, top, width, height), new Rectangle(end - width, top, width, height))
        {
            Hovered = _captionHovered,
            Pressed = _captionPressed,
        };
    }

    public void SetCaptionRegions(in RectangleF reserved, in RectangleF blankContent, in RectangleF systemIcon)
    {
        _styledCaptionBottom = Pixel(reserved.Bottom, Scale);
        _captionDrag = PhysicalCaptionRegion(reserved);
        _captionBlankContent = PhysicalCaptionRegion(blankContent);
        _captionSystemIcon = PhysicalCaptionRegion(systemIcon);
    }

    private Rectangle PhysicalCaptionRegion(in RectangleF region) => Rectangle.FromLTRB(
        Pixel(region.Left, Scale), Pixel(region.Top, Scale), Pixel(region.Right, Scale), Pixel(region.Bottom, Scale));

    private void RestoreCaptionHoverCursor()
    {
        _captionPointerMoving = false;
        if (Win32.GetCursorPos(out var point) == 0 || Win32.WindowFromPoint(point) != Handle)
        {
            ApplyNonClientCursor(Input.Cursor.Arrow);
            return;
        }

        nint packed = (nint)((uint)(ushort)point.X | ((uint)(ushort)point.Y << 16));
        // Include DWM buttons and native resize edges when restoring the cursor at its new location.
        var hit = Win32.SendMessage(Handle, 0x0084, 0, packed);
        _ = Win32.SendMessage(Handle, 0x0020, (nuint)Handle, (0x0200 << 16) | (ushort)hit);
    }

    private int CaptionHitTest(nint lParam)
    {
        var point = new Win32.Point { X = (short)lParam, Y = (short)(lParam >> 16) };
        if (Win32.ScreenToClient(Handle, ref point) == 0) { return 0; }

        if (options.Resizable && ConfirmedState == WindowState.Normal && Win32.GetClientRect(Handle, out var client) != 0)
        {
            var edges = ResizeThickness();
            bool left = point.X < edges.Width;
            bool right = point.X >= client.Right - RestoredPaintedResizeLane();
            if (point.Y < edges.Height) { return left ? 13 : right ? 14 : 12; }
            if (point.Y >= client.Bottom - edges.Height) { return left ? 16 : right ? 17 : 15; }
            if (left || right) { return left ? 10 : 11; }
        }

        if (Win32.GetCapture() != 0) { return 1; }
        int styledHit = _styledCaption ? CaptionButtonHit(CaptionButtonAt(point)) : 0;
        if (styledHit != 0) { return styledHit; }
        if (_captionSystemIcon.Contains(point.X, point.Y)) { return 3; } // HTSYSMENU
        return _captionDrag.Contains(point.X, point.Y) || _captionBlankContent.Contains(point.X, point.Y) ? 2 : 1;
    }
}

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameMargins
    {
        internal int Left, Right, Top, Bottom;
    }

    [LibraryImport("user32.dll")]
    internal static partial int GetCursorPos(out Point point);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    internal static partial int DwmSetWindowIntAttribute(nint window, uint attribute, in int value, int size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmIsCompositionEnabled(out int enabled);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmExtendFrameIntoClientArea(nint window, in FrameMargins margins);

    [LibraryImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    internal static partial int DwmGetWindowRectAttribute(nint window, uint attribute, out Rect value, int size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmDefWindowProc(nint window, uint message, nuint wParam, nint lParam, out nint result);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetricsForDpi(int index, uint dpi);
}
