namespace SoloUI.Platform.Wayland;

[Flags]
internal enum WaylandInputAuthority
{
    None = 0,
    Popup = 1,
    MoveResize = 2,
    Drag = 4,
    SystemMenu = 8,
    Activation = 16,
}

// Native serial authority belongs to the event that caused an operation, never
// the most recent input. Held presses survive an arbitrary number of motions.
internal sealed class WaylandInputOrigins
{
    private const int _capacity = 256;
    private static long _nextToken;
    private readonly Entry[] _entries = new Entry[_capacity];
    private int _next;

    internal InputOrigin Add(nint surface, nint seat, uint serial, WaylandInputAuthority authority, bool held = false)
    {
        int selected = _next;
        for (int offset = 0; offset < _entries.Length; offset++)
        {
            int candidate = (_next + offset) % _entries.Length;
            if (!_entries[candidate].Held)
            {
                selected = candidate;
                break;
            }
        }

        // If every bounded slot is held, retire the oldest slot rather than
        // growing storage. Its old token then refuses operations as stale.
        long token = Interlocked.Increment(ref _nextToken);
        if (token == 0)
        {
            token = Interlocked.Increment(ref _nextToken);
        }

        _entries[selected] = new Entry(new InputOrigin(token), surface, seat, serial, authority, held);
        _next = (selected + 1) % _entries.Length;
        return new InputOrigin(token);
    }

    internal bool TryGet(InputOrigin origin, nint surface, nint seat, WaylandInputAuthority authority, out uint serial)
    {
        serial = 0;
        if (origin == InputOrigin.None || authority == WaylandInputAuthority.None)
        {
            return false;
        }

        foreach (Entry entry in _entries)
        {
            if (entry.Origin == origin && entry.Surface == surface && entry.Seat == seat
                && (entry.Authority & authority) == authority)
            {
                serial = entry.Serial;
                return true;
            }
        }

        return false;
    }

    internal void Released(InputOrigin origin)
    {
        if (origin == InputOrigin.None)
        {
            return;
        }

        for (int index = 0; index < _entries.Length; index++)
        {
            ref Entry entry = ref _entries[index];
            if (entry.Origin == origin)
            {
                entry.Held = false;
                // A just-released press can still be the origin of a menu;
                // moving, resizing and dragging require its implicit grab.
                entry.Authority &= WaylandInputAuthority.Popup | WaylandInputAuthority.SystemMenu
                    | WaylandInputAuthority.Activation;
                return;
            }
        }
    }

    internal void ForgetSurface(nint surface)
    {
        for (int index = 0; index < _entries.Length; index++)
        {
            if (_entries[index].Surface == surface)
            {
                _entries[index] = default;
            }
        }
    }

    internal void Forget(InputOrigin origin)
    {
        if (origin == InputOrigin.None) { return; }
        for (int index = 0; index < _entries.Length; index++)
        {
            if (_entries[index].Origin != origin) { continue; }
            _entries[index] = default;
            return;
        }
    }

    internal void ForgetSeat(nint seat)
    {
        for (int index = 0; index < _entries.Length; index++)
        {
            if (_entries[index].Seat == seat)
            {
                _entries[index] = default;
            }
        }
    }

    private struct Entry(InputOrigin origin, nint surface, nint seat, uint serial, WaylandInputAuthority authority, bool held)
    {
        internal InputOrigin Origin = origin;
        internal nint Surface = surface;
        internal nint Seat = seat;
        internal uint Serial = serial;
        internal WaylandInputAuthority Authority = authority;
        internal bool Held = held;
    }
}
