using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsPlatform
{
    private readonly Origin[] _origins = new Origin[256];
    private long _originCounter;
    private long _dragCounter;

    internal DragSessionId NextDragSession() => new(++_dragCounter);

    internal void PumpOlePass()
    {
        var external = _nativeLoopDepth == 0;
        if (external)
        {
            _nativeLoopDepth++;
        }

        try
        {
            PumpModalPass();
        }
        finally
        {
            if (external)
            {
                LeaveNativeLoop();
            }
        }
    }

    internal long InputTimestamp
    {
        get
        {
            var milliseconds = unchecked((uint)(Environment.TickCount - Win32.GetMessageTime()));
            return Time.GetTimestamp() - ((milliseconds * Time.TimestampFrequency) / 1000);
        }
    }

    internal InputOrigin RecordOrigin(WindowsSurface surface, bool keyboard = false)
    {
        var token = ++_originCounter;
        _origins[(int)(token & 255)] = new(token, surface, keyboard);
        return new(token);
    }

    internal bool HasOrigin(WindowsSurface surface, InputOrigin origin)
    {
        var value = _origins[(int)(origin.Token & 255)];
        return origin.Token != 0 && value.Token == origin.Token &&
            value.Surface == (value.Keyboard ? surface.NativeKeyboardWindow : surface);
    }

    internal void RetireOrigin(WindowsSurface surface, InputOrigin origin)
    {
        int index = (int)(origin.Token & 255);
        if (_origins[index].Token == origin.Token && _origins[index].Surface == surface) { _origins[index] = default; }
    }

    internal PointerButton HeldButton(WindowsSurface surface, InputOrigin origin)
    {
        var button = _presses.Find(surface.Handle, origin);
        return button != PointerButton.None && surface.HasNativeGestureCapture && IsButtonHeld(button)
            ? button : PointerButton.None;
    }

    internal static bool IsButtonHeld(PointerButton button)
    {
        var swapped = Win32.GetSystemMetrics(23) != 0;
        var key = button switch
        {
            PointerButton.Left => swapped ? 2 : 1,
            PointerButton.Right => swapped ? 1 : 2,
            PointerButton.Middle => 4,
            PointerButton.Back => 5,
            PointerButton.Forward => 6,
            _ => 0,
        };
        return key != 0 && Win32.GetAsyncKeyState(key) < 0;
    }

    internal static bool InGrabChain(WindowsSurface surface)
    {
        for (WindowsSurface? current = surface; current is WindowsPopup popup; current = current.Owner)
        {
            if (popup.GrabsInput)
            {
                return true;
            }
        }

        return false;
    }
    private readonly record struct Origin(long Token, WindowsSurface Surface, bool Keyboard);
}
