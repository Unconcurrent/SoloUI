using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private readonly WindowsCursor _cursor = new();
    private WindowsCursor? _nonClientCursor;
    private bool _trackingMouse;
    private PointF _lastPointer;

    public void SetCursor(Cursor cursor) => _cursor.Set(cursor, Scale, OwnsCursor());

    private bool OwnsCursor() => _trackingMouse || Win32.GetCapture() == Handle;

    protected void ApplyNonClientCursor(Cursor cursor) => (_nonClientCursor ??= new()).Set(cursor, Scale, apply: true);

    private void DisposeInput()
    {
        _cursor.Dispose();
        _nonClientCursor?.Dispose();
    }

    private bool HandleInput(uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (message is 0x0245 or 0x0246 or 0x0247 or 0x0249 or 0x024a or 0x024c && HandleTouch(message, wParam)) { return true; }
        if (message is >= 0x0200 and <= 0x020e or 0x02a3)
        {
            if (message is 0x020a or 0x020e)
            {
                HandleWheel(message, wParam, lParam);
            }
            else
            {
                HandlePointer(message, wParam, lParam);
            }

            result = message is >= 0x020b and <= 0x020d ? 1 : 0;
            return true;
        }

        if (message is 0x0100 or 0x0101 or 0x0104 or 0x0105)
        {
            // Escape ends a drag a finger is carrying, as it ends one the mouse carries, and goes no further.
            if (message == 0x0100 && wParam == 0x1b && Platform.CancelTouchDrag()) { return true; }
            if (_nativeKeyboardActive)
            {
                HandleKey(message, (uint)wParam, (uint)lParam);
            }
            // Alt+Space is a routed default. Windows still owns Alt+F4 on a native title bar.
            return message is not (0x0104 or 0x0105) || wParam != 0x73;
        }

        if (message == 0x0020 && ((int)lParam & 0xffff) == 1)
        {
            _cursor.Apply();
            result = 1;
            return true;
        }

        return (message == 0x0106 && wParam == 0x20) || HandleText(message, wParam, lParam, out result);
    }

    private void HandleKey(uint message, uint vk, uint bits)
    {
        var down = message is 0x0100 or 0x0104;
        var repeat = (bits & 0x40000000) != 0;
        var key = WindowsKeys.Logical(vk, bits);
        var physical = WindowsKeys.Physical(bits);
        var origin = down ? Platform.RecordOrigin(this, keyboard: true) : InputOrigin.None;
        Events.KeyboardKey(new KeyInput(down, key, physical, WindowsKeys.ModifiersBefore(key, down), down && repeat,
            Platform.InputTimestamp, origin, WindowsKeys.TextStroke(vk)));
    }

    private void HandleWheel(uint message, nuint wParam, nint lParam)
    {
        var device = Platform.CurrentPointerDevice();
        var screen = DecodePoint(lParam);
        if (Platform.WheelTarget(screen) is not { } target || Win32.ScreenToClient(target.Handle, ref screen) == 0)
        {
            return;
        }

        var horizontal = message == 0x020e;
        var preferences = Win32.SystemParametersInfo(horizontal ? 0x006cU : 0x0068U, 0, out var setting, 0);
        var (delta, unit) = TranslateWheel(horizontal, unchecked((short)(wParam >> 16)), preferences != 0 ? setting : null);
        target.Events.Wheel(new WheelInput(target.LogicalPoint(screen), horizontal ? delta : 0, horizontal ? 0 : delta, unit,
            WindowsKeys.Modifiers(), Platform.InputTimestamp, InputOrigin.None, device));
    }

    internal static (float Delta, WheelUnit Unit) TranslateWheel(bool horizontal, short delta, uint? setting)
    {
        int signedDelta = horizontal ? delta : -delta;
        return !horizontal && setting == uint.MaxValue
            ? (signedDelta / 120f, WheelUnit.Pages)
            : (signedDelta * (float)(setting ?? 3) / 120f, WheelUnit.Lines);
    }

    private void HandlePointer(uint message, nuint wParam, nint lParam)
    {
        var device = message == 0x0200 ? Platform.CurrentPointerDevice() : PointerDeviceKind.Unknown;
        var time = Platform.InputTimestamp;
        var modifiers = WindowsKeys.Modifiers();
        if (message == 0x02a3)
        {
            _trackingMouse = false;
            Events.Pointer(new PointerInput(PointerInputKind.Leave, _lastPointer, PointerButton.None,
                PointerButtons.None, modifiers, time, InputOrigin.None));
            return;
        }

        var position = LogicalPoint(DecodePoint(lParam));
        var buttons = Buttons(wParam);
        _lastPointer = position;
        if (!_trackingMouse)
        {
            var track = new Win32.MouseTrack { Size = (uint)sizeof(Win32.MouseTrack), Window = Handle, Flags = 2 };
            _trackingMouse = Win32.TrackMouseEvent(ref track) != 0;
            Events.Pointer(new PointerInput(PointerInputKind.Enter, position, PointerButton.None, buttons,
                modifiers, time, InputOrigin.None));
        }

        var button = WindowsPresses.Button(message, (uint)wParam);
        var kind = button == PointerButton.None ? PointerInputKind.Move
            : WindowsPresses.IsRelease(message) ? PointerInputKind.Up : PointerInputKind.Down;
        var origin = kind == PointerInputKind.Move
            ? WindowsPlatform.InGrabChain(this) ? Platform.RecordOrigin(this) : InputOrigin.None
            : RecordPointerButton(button, kind == PointerInputKind.Up, buttons);
        Events.Pointer(new PointerInput(kind, position, button, buttons, modifiers, time, origin, device));
    }

    private static PointerButtons Buttons(nuint flags) => (PointerButtons)
        ((flags & 1) | ((flags & 2) << 1) | ((flags & 0x10) >> 3) | ((flags & 0x60) >> 2));

    private static Win32.Point DecodePoint(nint packed) => new()
    {
        X = unchecked((short)packed),
        Y = unchecked((short)(packed >> 16)),
    };
}
