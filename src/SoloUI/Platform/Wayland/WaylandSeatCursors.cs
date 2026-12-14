using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

// Each seat retains its own pointer authority, animation and bounded images.
[SupportedOSPlatform("linux")]
internal sealed class WaylandSeatCursors(WaylandDesktop desktop, IReadOnlyList<WaylandSurfaceAdapter> surfaces) : IDisposable
{
    private readonly List<Entry> _entries = [];

    internal long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (Entry entry in _entries)
            {
                deadline = Math.Min(deadline, entry.Cursor.Deadline);
            }

            return deadline;
        }
    }

    internal Result<PlatformException> Update()
    {
        foreach (WaylandSeat seat in desktop.Seats)
        {
            if (seat.Pointer is not null && !Contains(seat))
            {
                _entries.Add(new(seat, new(desktop.Globals, desktop.CursorShapes, desktop.Time,
                    Environment.GetEnvironmentVariable("XCURSOR_THEME"), 24)));
            }
        }

        for (int index = _entries.Count - 1; index >= 0; index--)
        {
            Entry entry = _entries[index];
            if (!entry.Seat.Proxy.IsBound)
            {
                entry.Cursor.Dispose();
                if (!entry.Cursor.HasLiveStorage)
                {
                    _entries.RemoveAt(index);
                }

                continue;
            }

            WaylandPointer? pointer = entry.Seat.Pointer;
            WaylandSurfaceAdapter? surface = Find(pointer?.Focus ?? 0);
            var result = surface is null
                ? entry.Cursor.SetNamed(null, Input.SystemCursor.Arrow, 1)
                : entry.Cursor.Set(pointer, surface.Cursor, surface.Scale);
            if (!result.IsSuccess)
            {
                return result;
            }
        }

        return default;
    }

    public void Dispose()
    {
        foreach (Entry entry in _entries)
        {
            entry.Cursor.Dispose();
        }
    }

    internal void ReleaseAfterDisconnect()
    {
        foreach (Entry entry in _entries)
        {
            entry.Cursor.ReleaseAfterDisconnect();
        }

        _entries.Clear();
    }

    private bool Contains(WaylandSeat seat)
    {
        foreach (Entry entry in _entries)
        {
            if (ReferenceEquals(entry.Seat, seat))
            {
                return true;
            }
        }

        return false;
    }

    private WaylandSurfaceAdapter? Find(nint handle)
    {
        if (handle == 0)
        {
            return null;
        }

        for (int index = 0; index < surfaces.Count; index++)
        {
            WaylandSurfaceAdapter surface = surfaces[index];
            if (surface.HasNativeInput && surface.InputHandle == handle)
            {
                return surface;
            }
        }

        return null;
    }

    private sealed record Entry(WaylandSeat Seat, WaylandCursorPresenter Cursor);
}
