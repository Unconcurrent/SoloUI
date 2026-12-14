using System.Drawing;

namespace SoloUI.Platform.X11;

[Flags]
internal enum X11InputAuthority
{
    None = 0,
    Popup = 1,
    MoveResize = 2,
    Drag = 4,
    SystemMenu = 8,
    Activation = 16,
}

// Native XIDs can be reused. The managed surface identity and bounded token
// must both match; no operation borrows a newer event's timestamp or position.
internal sealed class X11Origins
{
    private readonly X11Origin[] _entries = new X11Origin[256];
    private long _next;
    private int _nextEntry;

    internal InputOrigin Add(object surface, ushort device, uint timestamp, PointF rootPosition,
        uint button, X11InputAuthority authority, bool held = false)
    {
        long token = _next == long.MaxValue ? 1 : _next + 1;
        _next = token;
        int available = _nextEntry;
        for (int offset = 0; offset < _entries.Length; offset++)
        {
            int candidate = (_nextEntry + offset) % _entries.Length;
            if (!_entries[candidate].Held) { available = candidate; break; }
        }
        _entries[available] = new(token, surface, device, timestamp, rootPosition, button, authority, held);
        _nextEntry = (available + 1) % _entries.Length;
        return new(token);
    }

    internal bool TryGet(object surface, InputOrigin origin, X11InputAuthority authority, out X11Origin native)
    {
        if (origin.Token > 0 && authority != X11InputAuthority.None)
        {
            foreach (var entry in _entries)
            {
                if (entry.Token == origin.Token && ReferenceEquals(entry.Surface, surface) &&
                    (entry.Authority & authority) == authority)
                {
                    native = entry;
                    return true;
                }
            }
        }
        native = default;
        return false;
    }

    internal void Release(object surface, ushort device, uint button)
    {
        for (int index = 0; index < _entries.Length; index++)
        {
            ref var entry = ref _entries[index];
            if (entry.Held && ReferenceEquals(entry.Surface, surface) && entry.Device == device && entry.Button == button)
            {
                entry = entry with
                {
                    Held = false,
                    Authority = entry.Authority & ~(X11InputAuthority.Drag | X11InputAuthority.MoveResize),
                };
            }
        }
    }

    internal void Forget(object surface)
    {
        for (int index = 0; index < _entries.Length; index++)
        {
            if (ReferenceEquals(_entries[index].Surface, surface))
            {
                _entries[index] = default;
            }
        }
    }

    internal void Forget(InputOrigin origin)
    {
        for (int index = 0; index < _entries.Length; index++)
        {
            if (_entries[index].Token == origin.Token) { _entries[index] = default; return; }
        }
    }
}

internal readonly record struct X11Origin(long Token, object? Surface, ushort Device, uint Timestamp,
    PointF RootPosition, uint Button, X11InputAuthority Authority, bool Held);
