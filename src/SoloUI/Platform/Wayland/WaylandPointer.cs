using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandPointer : IWaylandEvents, IDisposable
{
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _proxy;
    private WaylandProxy? _hold;
    private readonly InputOrigin[] _pressOrigins = new InputOrigin[5];
    private readonly uint[] _pressSerials = new uint[5];
    private PointF _position;
    private PointerButtons _buttons;
    private readonly WaylandScrollFrame _scroll;

    internal WaylandPointer(WaylandConnection connection, WaylandSeatContext context)
    {
        _context = context;
        _scroll = new(context.WheelLines);
        _proxy = new WaylandProxy(connection, this);
    }

    internal WaylandProxy Proxy => _proxy;

    internal nint Focus { get; private set; }

    internal uint EnterSerial { get; private set; }

    internal void BindHoldGesture(WaylandConnection connection, WaylandProxy gestures)
    {
        Span<WaylandArgument> arguments = [default, new() { Pointer = _proxy.Handle }];
        nint handle = gestures.Create((uint)ZwpPointerGesturesV1Request.GetHoldGesture,
            connection.Protocols.ZwpPointerGestureHoldV1, arguments, gestures.Version);
        if (handle != 0)
        {
            _hold = new(connection, this);
            _hold.Bind(handle);
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _hold))
        {
            if (opcode == (uint)ZwpPointerGestureHoldV1Event.Begin)
            {
                _context.FingerScroll.HoldBegan(arguments[2].Pointer, Focus);
            }
            return;
        }

        switch ((WlPointerEvent)opcode)
        {
            case WlPointerEvent.Enter:
                ArriveForPopupTransfer(arguments[1].Pointer);
                Focus = arguments[1].Pointer;
                EnterSerial = arguments[0].Unsigned;
                _position = Position(arguments[2], arguments[3]);
                Emit(PointerInputKind.Enter, PointerButton.None, EnterSerial, WaylandInputAuthority.None,
                    _context.Time.GetTimestamp());
                break;
            case WlPointerEvent.Leave:
                if (Focus == arguments[1].Pointer)
                {
                    _context.FingerScroll.Interrupt();
                    if (!BeginPopupTransfer(arguments[0].Unsigned))
                    {
                        LoseFocus(arguments[0].Unsigned);
                    }
                }

                break;
            case WlPointerEvent.Motion:
                _position = Position(arguments[1], arguments[2]);
                Emit(PointerInputKind.Move, PointerButton.None, 0, WaylandInputAuthority.None,
                    _context.EventClock.Timestamp(arguments[0].Unsigned));
                break;
            case WlPointerEvent.Button:
                Button(arguments[0].Unsigned, arguments[2].Unsigned, arguments[3].Unsigned != 0,
                    _context.EventClock.Timestamp(arguments[1].Unsigned));
                break;
            case WlPointerEvent.Axis:
                Axis(arguments[1].Unsigned, arguments[2].Signed / 256f,
                    _context.EventClock.Timestamp(arguments[0].Unsigned));
                break;
            case WlPointerEvent.AxisSource:
                _scroll.Source = arguments[0].Unsigned;
                break;
            case WlPointerEvent.AxisStop:
                _scroll.StopAxis(arguments[1].Unsigned, _context.EventClock.Timestamp(arguments[0].Unsigned));
                break;
            case WlPointerEvent.AxisDiscrete:
                _scroll.AddDiscrete(arguments[0].Unsigned, arguments[1].Signed);
                break;
            case WlPointerEvent.AxisValue120:
                _scroll.AddValue120(arguments[0].Unsigned, arguments[1].Signed);
                break;
            case WlPointerEvent.Frame:
                FlushScroll();
                break;
        }
    }

    internal void SetWheelLines(float lines) => _scroll.LinesPerNotch = lines;

    internal void ForgetSurface(nint surface)
    {
        if (_pendingPressOwner?.Handle == surface) { FlushUnfinishedPopupTransfer(); }
        if (_transferredPressOwner?.Handle == surface) { EndTransferredPress(notify: false); }
        if (Focus == surface)
        {
            LoseFocus(0, notify: false);
        }
    }

    public void Dispose()
    {
        var failures = default(CleanupFailures);
        failures.Capture(this, static pointer => pointer.LoseFocus(0, notify: false));
        if (_hold is { } hold)
        {
            _hold = null;
            failures.Capture(hold, static proxy => proxy.Destroy((uint)ZwpPointerGestureHoldV1Request.Destroy));
            failures.Capture(hold, static proxy => proxy.Dispose());
        }
        if (_proxy.Version >= 3)
        {
            failures.Capture(_proxy, static proxy => proxy.Destroy((uint)WlPointerRequest.Release));
        }

        failures.Capture(_proxy, static proxy => proxy.Dispose());
        failures.ThrowIfAny();
    }

    private void Button(uint serial, uint code, bool pressed, long timestamp)
    {
        PointerButton button = code switch
        {
            0x110 => PointerButton.Left,
            0x111 => PointerButton.Right,
            0x112 => PointerButton.Middle,
            0x113 or 0x116 => PointerButton.Back,
            0x114 or 0x115 => PointerButton.Forward,
            _ => PointerButton.None,
        };
        if (button == PointerButton.None || !_context.Surfaces.TryGetValue(Focus, out WaylandInputSurface? surface))
        {
            return;
        }

        _context.NoteClipboardInput(serial);
        if (pressed) { _context.FingerScroll.Interrupt(); }
        int index = (int)button - 1;
        var flag = (PointerButtons)(1 << index);
        InputOrigin origin;
        InputOrigin released = InputOrigin.None;
        if (pressed)
        {
            if (button == PointerButton.Left && (_transferredSourceButtons & PointerButtons.Left) != 0)
            {
                EndTransferredPress(notify: true);
            }
            _buttons |= flag;
            origin = _context.Origins.Add(Focus, _context.Seat.Handle, serial,
                WaylandInputAuthority.Popup | WaylandInputAuthority.MoveResize | WaylandInputAuthority.Drag
                    | WaylandInputAuthority.SystemMenu | WaylandInputAuthority.Activation, held: true);
            _pressOrigins[index] = origin;
            _pressSerials[index] = serial;
        }
        else
        {
            released = _pressOrigins[index];
            _buttons &= ~flag;
            // A menu activated by release continues this button's causal press,
            // rather than borrowing a different input's most recent serial.
            uint pressSerial = _pressOrigins[index] == InputOrigin.None ? serial : _pressSerials[index];
            origin = _context.Origins.Add(Focus, _context.Seat.Handle, pressSerial,
                WaylandInputAuthority.Popup | WaylandInputAuthority.SystemMenu | WaylandInputAuthority.Activation);
            _context.DragPressReleased?.Invoke(_pressOrigins[index]);
            _context.Origins.Released(_pressOrigins[index]);
            _pressOrigins[index] = default;
        }

        var input = new PointerInput(pressed ? PointerInputKind.Down : PointerInputKind.Up, _position, button,
            _buttons, _context.Modifiers, timestamp, origin);
        DeliverButtonToTransfer(in input, surface, released);
    }

    private void Axis(uint axis, float amount, long timestamp)
    {
        _scroll.AddAxis(axis, amount, timestamp);
        if (_proxy.Version < 5)
        {
            FlushScroll();
        }
    }

    private void FlushScroll()
    {
        var finger = _context.FingerScroll.Frame(_scroll.Source, _scroll.Motion, _scroll.Stop, _scroll.StopTimestamp,
            _context.Time.GetTimestamp());
        EmitScroll(WheelUnit.Lines, default);
        EmitScroll(WheelUnit.Pixels, finger);
        _scroll.Clear();
    }

    private void EmitScroll(WheelUnit unit, WheelFingerInput finger)
    {
        if (!_context.Surfaces.TryGetValue(Focus, out WaylandInputSurface? surface))
        {
            return;
        }

        if (!_scroll.TryCreateInput(_position, unit, _context.Modifiers, out var input))
        {
            if ((finger.Motion | finger.Stop) != WheelAxes.None)
            {
                surface.Events.Wheel(new(_position, 0, 0, unit, _context.Modifiers,
                    _scroll.HasTimestamp ? _scroll.Timestamp : finger.StopTimestamp, InputOrigin.None, Finger: finger));
            }
            return;
        }

        long timestamp = _scroll.HasTimestamp ? _scroll.Timestamp : _context.Time.GetTimestamp();
        var origin = _context.Origins.Add(Focus, _context.Seat.Handle, 0, WaylandInputAuthority.None);
        surface.Events.Wheel(input with { Timestamp = timestamp, Origin = origin, Finger = finger });
    }

    private void Emit(PointerInputKind kind, PointerButton button, uint serial, WaylandInputAuthority authority, long timestamp)
    {
        if (_context.Surfaces.TryGetValue(Focus, out WaylandInputSurface? surface))
        {
            if (kind == PointerInputKind.Move && surface.Popup is { } popup
                && popup.TryGetGrabSerial(_context.Seat.Handle, out uint grabSerial))
            {
                serial = grabSerial;
                authority = WaylandInputAuthority.Popup;
            }

            var origin = _context.Origins.Add(Focus, _context.Seat.Handle, serial, authority);
            var input = new PointerInput(kind, _position, button, _buttons, _context.Modifiers,
                timestamp, origin);
            surface.Events.Pointer(input);
        }
    }

    internal void Reset()
    {
        FlushUnfinishedPopupTransfer();
        LoseFocus(0);
    }

    private void LoseFocus(uint serial, bool notify = true)
    {
        EndTransferredPress(notify);
        _context.FingerScroll.Interrupt();
        _scroll.Clear();
        if (notify && _context.Surfaces.TryGetValue(Focus, out WaylandInputSurface? surface))
        {
            if (_buttons != PointerButtons.None)
            {
                surface.Events.PointerCaptureLost();
            }

            _buttons = PointerButtons.None;
            Emit(PointerInputKind.Leave, PointerButton.None, serial, WaylandInputAuthority.None, _context.Time.GetTimestamp());
        }

        ClearPressedButtons();
        Focus = 0;
        EnterSerial = 0;
    }

    private void ClearPressedButtons()
    {
        foreach (InputOrigin origin in _pressOrigins)
        {
            _context.Origins.Released(origin);
        }

        _pressOrigins.AsSpan().Clear();
        _buttons = PointerButtons.None;
    }

    private static PointF Position(WaylandArgument x, WaylandArgument y) => new(x.Signed / 256f, y.Signed / 256f);
}
