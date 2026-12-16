using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandTouch : IWaylandEvents, IDisposable
{
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _proxy;
    private readonly Dictionary<int, Contact> _contacts = [];
    private readonly List<(WaylandInputSurface Surface, TouchInput Input)> _frame = [];

    internal WaylandTouch(WaylandConnection connection, WaylandSeatContext context, nint handle)
    {
        _context = context;
        _proxy = new WaylandProxy(connection, this);
        _proxy.Bind(handle);
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        switch ((WlTouchEvent)opcode)
        {
            case WlTouchEvent.Down:
                Down(arguments);
                break;
            case WlTouchEvent.Motion:
                Motion(arguments);
                break;
            case WlTouchEvent.Up:
                Up(arguments);
                break;
            case WlTouchEvent.Frame:
                foreach (var (surface, input) in _frame)
                {
                    if (surface.IsRegistered(_context.Surfaces)) { surface.Events.Touch(in input); }
                }
                _frame.Clear();
                break;
            case WlTouchEvent.Cancel:
                Cancel();
                break;
        }
    }

    private void Down(WaylandArgument* arguments)
    {
        nint handle = arguments[2].Pointer;
        if (!_context.Surfaces.TryGetValue(handle, out var surface)) { return; }
        var id = arguments[3].Signed;
        uint serial = arguments[0].Unsigned;
        _context.NoteClipboardInput(serial);
        _context.FingerScroll.Interrupt();
        var origin = _context.Origins.Add(handle, _context.Seat.Handle, serial,
            WaylandInputAuthority.Popup | WaylandInputAuthority.MoveResize | WaylandInputAuthority.Drag
                | WaylandInputAuthority.Activation, held: true);
        var point = Position(arguments[4], arguments[5]);
        var contact = new Contact(surface, point, origin);
        _contacts[id] = contact;
        Queue(id, contact, TouchInputKind.Down, arguments[1].Unsigned);
    }

    private void Motion(WaylandArgument* arguments)
    {
        var id = arguments[1].Signed;
        if (!_contacts.TryGetValue(id, out var contact)) { return; }
        contact = contact with { Position = Position(arguments[2], arguments[3]) };
        _contacts[id] = contact;
        Queue(id, contact, TouchInputKind.Move, arguments[0].Unsigned);
    }

    private void Up(WaylandArgument* arguments)
    {
        var id = arguments[2].Signed;
        if (!_contacts.Remove(id, out var contact)) { return; }
        _context.Origins.Released(contact.Origin);
        Queue(id, contact, TouchInputKind.Up, arguments[1].Unsigned);
    }

    private void Queue(int id, Contact contact, TouchInputKind kind, uint time) =>
        _frame.Add((contact.Surface, new(kind, Key(id), contact.Position, _context.EventClock.Timestamp(time), contact.Origin)));

    private TouchKey Key(int id) => new(_context.Seat.Handle, id);

    private void Cancel()
    {
        foreach (var (surface, input) in _frame)
        {
            // A framed up can be invalidated by cancel before the frame arrives.
            if (input.Kind == TouchInputKind.Up && surface.IsRegistered(_context.Surfaces))
            {
                _context.Origins.Forget(input.Origin);
                surface.Events.Touch(input with { Kind = TouchInputKind.Cancel });
            }
        }
        _frame.Clear();
        foreach (var (id, contact) in _contacts)
        {
            _context.Origins.Forget(contact.Origin);
            if (contact.Surface.IsRegistered(_context.Surfaces))
            {
                contact.Surface.Events.Touch(new(TouchInputKind.Cancel, Key(id), contact.Position, _context.Time.GetTimestamp(), default));
            }
        }
        _contacts.Clear();
    }

    internal void ForgetSurface(nint surface)
    {
        _frame.RemoveAll(entry => entry.Surface.Handle == surface);
        foreach (var id in _contacts.Where(pair => pair.Value.Surface.Handle == surface).Select(pair => pair.Key).ToArray())
        {
            _contacts.Remove(id);
        }
    }

    public void Dispose()
    {
        Cancel();
        if (_proxy.Version >= 3) { _proxy.Destroy((uint)WlTouchRequest.Release); }
        _proxy.Dispose();
    }

    private static PointF Position(WaylandArgument x, WaylandArgument y) => new(x.Signed / 256f, y.Signed / 256f);

    private readonly record struct Contact(WaylandInputSurface Surface, PointF Position, InputOrigin Origin);
}
