using System.Drawing;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private bool _pointerInside;
    private PointerButtons _held;
    private KeyModifiers _modifiers;
    private readonly PressLease[] _presses = new PressLease[5];
    private readonly record struct PressLease(InputOrigin Origin, nint Event, nuint NativeMask);
    private MacTextInput? _textInput;
    private bool _magnifying;
    private float _cumulativeMagnification;

    internal MacTextInput TextInput => _textInput ??= new(this, Events);

    internal PointerButtons HeldButtons => _held;

    protected void ReleaseInput()
    {
        EndMagnification(false, 0);
        RetireDirectTouches();
        if (_held == PointerButtons.None) { return; }
        RetirePresses();
        Events.PointerCaptureLost();
    }

    internal bool DispatchInput(nint nativeEvent, int type, MacPoint? popupLocation = null, InputOrigin continuingPress = default,
        PointerButtons sourceButtons = PointerButtons.None)
    {
        if (!_shown) { return false; }

        if (type == 30)
        {
            DispatchMagnification(nativeEvent);
            return true;
        }
        if (type == 20 && _magnifying)
        {
            EndMagnification(true, Platform.EventTimestamp(nativeEvent));
            return true;
        }

        if (type == 12)
        {
            DispatchModifier(nativeEvent);
            return true;
        }
        if (type is 10 or 11)
        {
            DispatchKey(nativeEvent, type == 10);
            return true;
        }

        if (type is not (>= 1 and <= 9 or 22 or >= 25 and <= 27)) { return false; }
        var location = popupLocation ?? Point(nativeEvent, Selector("locationInWindow"));
        var position = LocalPoint(location, out var size);
        bool inside = type != 9 && position.X >= 0 && position.Y >= 0 && position.X < size.Width && position.Y < size.Height;
        var modifiers = _modifiers = MacKeys.Modifiers((nuint)Get(nativeEvent, Selector("modifierFlags")));
        long timestamp = Platform.EventTimestamp(nativeEvent);
        if (_pointerInside != inside)
        {
            _pointerInside = inside;
            Events.Pointer(new(inside ? PointerInputKind.Enter : PointerInputKind.Leave, position,
                PointerButton.None, _held, modifiers, timestamp, default));
        }
        if (type == 22)
        {
            if (!inside) { return false; }
            DispatchWheel(nativeEvent, position, modifiers, timestamp);
            return true;
        }

        return DispatchPointer(nativeEvent, type, position, inside, modifiers, timestamp, continuingPress, sourceButtons);
    }

    private void DispatchMagnification(nint nativeEvent)
    {
        var phase = (nuint)Get(nativeEvent, Selector("phase"));
        long time = Platform.EventTimestamp(nativeEvent);
        if ((phase & 16) != 0)
        {
            EndMagnification(false, time);
            return;
        }
        if ((phase & 1) != 0) { EndMagnification(false, time); }
        if (!_magnifying && (phase & 8) != 0) { return; }

        var position = LocalPoint(Point(nativeEvent, Selector("locationInWindow")));
        if (!_magnifying)
        {
            _magnifying = true;
            _cumulativeMagnification = 1;
            Events.Touch(new(TouchInputKind.MagnifyStart, default, position, time, default));
        }
        var delta = (float)Number(nativeEvent, Selector("magnification"));
        if (delta != 0 && float.IsFinite(delta))
        {
            float next = Math.Clamp(_cumulativeMagnification + delta, 0.001f, 1000f);
            float multiplier = next / _cumulativeMagnification;
            _cumulativeMagnification = next;
            Events.Touch(new(TouchInputKind.MagnifyUpdate, default, position, time, default, multiplier));
        }
        if ((phase & 8) != 0) { EndMagnification(true, time); }
    }

    private void EndMagnification(bool completed, long time)
    {
        if (!_magnifying) { return; }
        _magnifying = false;
        Events.Touch(new(completed ? TouchInputKind.MagnifyEnd : TouchInputKind.MagnifyCancel, default, default, time, default));
    }

    private void DispatchWheel(nint nativeEvent, PointF position, KeyModifiers modifiers, long timestamp)
    {
        bool precise = Boolean(nativeEvent, Selector("hasPreciseScrollingDeltas")) != 0;
        float x = (float)-Number(nativeEvent, Selector("scrollingDeltaX"));
        float y = (float)-Number(nativeEvent, Selector("scrollingDeltaY"));
        // AppKit applies the device direction preference and delivers its own momentum events.
        if (x != 0 || y != 0)
        {
            bool momentum = Get(nativeEvent, Selector("momentumPhase")) != 0;
            // Only touch surfaces report phases. A wheel can also have precise deltas.
            bool touch = momentum || Get(nativeEvent, Selector("phase")) != 0;
            Events.Wheel(new(position, x, y, precise ? WheelUnit.Pixels : WheelUnit.Lines, modifiers, timestamp,
                default, touch ? PointerDeviceKind.Trackpad : PointerDeviceKind.Unknown, IsInertial: momentum));
        }
    }

    private bool DispatchPointer(nint nativeEvent, int type, PointF position, bool inside,
        KeyModifiers modifiers, long timestamp, InputOrigin continuingPress, PointerButtons sourceButtons)
    {
        if (type is 8 or 9 || (!inside && _held == PointerButtons.None && continuingPress == InputOrigin.None)) { return false; }
        bool down = type is 1 or 3 or 25;
        bool up = type is 2 or 4 or 26;
        var button = down || up ? Button((int)Get(nativeEvent, Selector("buttonNumber"))) : PointerButton.None;
        if ((down || up) && button == PointerButton.None) { return false; }
        var flag = ButtonFlag(button);
        var origin = down || up || this is MacPopup ? Platform.RememberInput(this) : default;
        if (down)
        {
            _held |= flag;
            int nativeButton = (int)Get(nativeEvent, Selector("buttonNumber"));
            ReleasePress(button);
            _presses[(int)button - 1] = new(origin, Get(nativeEvent, Selector("retain")), (nuint)1 << nativeButton);
        }
        if (up)
        {
            _held &= ~flag;
            ReleasePress(button);
        }
        Events.Pointer(new(down ? PointerInputKind.Down : up ? PointerInputKind.Up : PointerInputKind.Move,
            position, button, _held | sourceButtons, modifiers, timestamp, origin,
            ContinuingPress: continuingPress, OutsideSurface: !inside,
            CaptureHasHeldButtons: continuingPress == InputOrigin.None ? null : _held != PointerButtons.None,
            ContinuingPressHasHeldButtons: continuingPress == InputOrigin.None ? null : sourceButtons != PointerButtons.None));
        return true;
    }

    internal KeyInput ReadKey(nint nativeEvent, bool down)
    {
        var physical = MacKeys.Physical((ushort)Get(nativeEvent, Selector("keyCode")));
        nuint flags = (nuint)Get(nativeEvent, Selector("modifierFlags"));
        var modifiers = MacKeys.Modifiers(flags);
        var unmodified = Get(nativeEvent, Selector("charactersByApplyingModifiers:"), (nuint)0);
        var logical = MacKeys.Logical(unmodified, physical);
        bool repeat = down && Boolean(nativeEvent, Selector("isARepeat")) != 0;
        var origin = down ? Platform.RememberInput(this) : default;
        var stroke = MacKeys.TextStroke(unmodified, nativeEvent, flags, modifiers);
        return new(down, logical, physical, modifiers, repeat, Platform.EventTimestamp(nativeEvent), origin, stroke);
    }

    private void DispatchKey(nint nativeEvent, bool down)
    {
        var key = ReadKey(nativeEvent, down);
        nuint flags = (nuint)Get(nativeEvent, Selector("modifierFlags"));
        var modifiers = _modifiers = key.Modifiers;
        Events.KeyboardKey(key);
        if (!down || _textInput is not { HasRecipient: true } textInput ||
            (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) { return; }
        if (textInput.AcceptsComposition)
        {
            nint context = Get(ContentView, Selector("inputContext"));
            if (context != 0 && Boolean(context, Selector("handleEvent:"), nativeEvent) != 0) { return; }
        }
        nint text = Get(nativeEvent, Selector("characters"));
        int length = checked((int)Get(text, Selector("length")));
        if (length == 0) { return; }
        Span<char> characters = length <= 32 ? stackalloc char[length] : new char[length];
        MacServices.CopyText(text, characters);
        if (!char.IsControl(characters[0]) && characters[0] is not (>= '\uf700' and <= '\uf8ff'))
        {
            Events.KeyboardText(characters);
        }
    }

    private void DispatchModifier(nint nativeEvent)
    {
        var physical = MacKeys.Physical((ushort)Get(nativeEvent, Selector("keyCode")));
        nuint flags = (nuint)Get(nativeEvent, Selector("modifierFlags"));
        var before = _modifiers;
        _modifiers = MacKeys.Modifiers(flags);
        if (MacKeys.ModifierDown(physical, flags) is not { } down) { return; }
        Events.KeyboardKey(new(down, physical, physical, before, false,
            Platform.EventTimestamp(nativeEvent), down ? Platform.RememberInput(this) : default, MacKeys.TextStroke(0, 0, flags, 0)));
    }

    internal PointF LocalPoint(MacPoint window) => LocalPoint(window, out _);

    private PointF LocalPoint(MacPoint window, out MacSize size)
    {
        var view = Point(ContentView, Selector("convertPoint:fromView:"), window, 0);
        var bounds = Rect(ContentView, Selector("bounds"));
        size = bounds.Size;
        return new((float)(view.X - bounds.Origin.X), (float)(bounds.Origin.Y + bounds.Size.Height - view.Y));
    }

    internal nint PressEvent(InputOrigin origin)
    {
        if (origin == InputOrigin.None) { return 0; }
        nuint held = (nuint)Get(Class("NSEvent"), Selector("pressedMouseButtons"));
        foreach (var press in _presses)
        {
            if (press.Origin == origin && (held & press.NativeMask) != 0) { return press.Event; }
        }
        return 0;
    }

    private void ReleasePress(PointerButton button)
    {
        ref var press = ref _presses[(int)button - 1];
        Send(press.Event, Selector("release"));
        press = default;
    }

    private void RetirePresses()
    {
        foreach (ref var press in _presses.AsSpan())
        {
            Send(press.Event, Selector("release"));
            press = default;
        }
        _held = PointerButtons.None;
    }

    internal void RetireOpeningPress()
    {
        _held &= ~PointerButtons.Left;
        ReleasePress(PointerButton.Left);
    }

    private static PointerButton Button(int button) => button switch
    {
        0 => PointerButton.Left,
        1 => PointerButton.Right,
        2 => PointerButton.Middle,
        3 => PointerButton.Back,
        4 => PointerButton.Forward,
        _ => PointerButton.None,
    };

    private static PointerButtons ButtonFlag(PointerButton button) => button switch
    {
        PointerButton.Left => PointerButtons.Left,
        PointerButton.Right => PointerButtons.Right,
        PointerButton.Middle => PointerButtons.Middle,
        PointerButton.Back => PointerButtons.Back,
        PointerButton.Forward => PointerButtons.Forward,
        _ => PointerButtons.None,
    };
}
