using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

// Four independent committed cursor surfaces let cached immutable images be
// selected again without reattaching a busy buffer or inventing another lease.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandCursorImages : IWaylandEvents, IWaylandBufferEvents, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly WaylandCursorSlot[] _slots;
    private byte[] _content = [];
    private byte[] _padded = [];
    private WaylandCursorSlot? _current;
    private long _use;
    private bool _disposed;

    internal WaylandCursorImages(in WaylandWindowGlobals globals)
    {
        _globals = globals;
        _slots = [new(globals, this, this), new(globals, this, this), new(globals, this, this), new(globals, this, this)];
    }

    internal bool WaitingForBuffer { get; private set; }

    internal WaylandCursorGeometry? CurrentGeometry => _current?.Geometry;

    internal bool HasLiveStorage
    {
        get
        {
            foreach (WaylandCursorSlot slot in _slots)
            {
                if (!slot.Buffer.IsDisposed)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal Result<bool, PlatformException> Present(WaylandPointer pointer, in WaylandCursorSource source, float scale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source.Owner);
        if (pointer.Focus == 0)
        {
            WaitingForBuffer = false;
            return new(true);
        }

        var geometry = WaylandCursorGeometry.Create(source.Size, source.HotSpot, scale, _globals.Viewporter is { IsBound: true });
        foreach (WaylandCursorSlot slot in _slots)
        {
            if (ReferenceEquals(slot.Owner, source.Owner) && slot.Identity == source.Identity && slot.Geometry == geometry)
            {
                // Its surface still has the previously committed immutable image.
                // Setting a cursor surface does not require another buffer attach.
                slot.Select(pointer, geometry);
                _current = slot;
                slot.LastUse = ++_use;
                WaitingForBuffer = false;
                return new(true);
            }
        }

        WaylandCursorSlot? available = FindFree(geometry.BufferSize);
        if (available is null)
        {
            RetireOldest();
            WaitingForBuffer = true;
            return new(false);
        }

        int contentLength = Bitmap.GetPixelLength(geometry.ContentSize.Width, geometry.ContentSize.Height);
        int paddedLength = Bitmap.GetPixelLength(geometry.BufferSize.Width, geometry.BufferSize.Height);
        EnsureCapacity(ref _content, contentLength);
        EnsureCapacity(ref _padded, paddedLength);
        WaylandCursorPixels.Prepare(source.Pixels, source.PixelSize.Width, source.PixelSize.Height, geometry,
            _content.AsSpan(0, contentLength), _padded.AsSpan(0, paddedLength));
        var prepared = available.Prepare(pointer, _padded.AsSpan(0, paddedLength), geometry);
        if (!prepared.IsSuccess)
        {
            return new(prepared.Error);
        }

        available.Owner = source.Owner;
        available.Identity = source.Identity;
        available.Geometry = geometry;
        available.LastUse = ++_use;
        _current = available;
        WaitingForBuffer = false;
        return new(true);
    }

    internal void CancelPending()
    {
        WaitingForBuffer = false;
        _current = null;
    }

    public void BufferReleased(WaylandShmBuffer buffer)
    {
        // Wait already returns for this native event. The active cursor owner
        // retries its pending immutable source after native dispatch finishes.
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        // Cursor output notifications do not belong to a framework input route.
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            WaitingForBuffer = false;
            foreach (WaylandCursorSlot slot in _slots)
            {
                slot.Dispose();
            }

            _current = null;
            _content = [];
            _padded = [];
        }
    }

    internal void ReleaseAfterDisconnect()
    {
        Dispose();
        foreach (WaylandCursorSlot slot in _slots)
        {
            slot.Buffer.ReleaseAfterDisconnect();
        }
    }

    private WaylandCursorSlot? FindFree(Size size)
    {
        WaylandCursorSlot? candidate = null;
        foreach (WaylandCursorSlot slot in _slots)
        {
            if (slot.Buffer.IsBusy || ReferenceEquals(slot, _current))
            {
                continue;
            }

            if (candidate is null || (slot.Buffer.PixelSize == size && candidate.Buffer.PixelSize != size)
                || (slot.Buffer.PixelSize == candidate.Buffer.PixelSize && slot.LastUse < candidate.LastUse))
            {
                candidate = slot;
            }
        }

        return candidate;
    }

    private void RetireOldest()
    {
        WaylandCursorSlot? oldest = null;
        foreach (WaylandCursorSlot slot in _slots)
        {
            if (!ReferenceEquals(slot, _current) && slot.Owner is not null
                && (oldest is null || slot.LastUse < oldest.LastUse))
            {
                oldest = slot;
            }
        }

        // An inactive committed surface may retain its buffer indefinitely.
        // Detach one before waiting, preserving the currently displayed cursor.
        oldest?.Retire();
    }

    private static void EnsureCapacity(ref byte[] storage, int length)
    {
        if (storage.Length < length)
        {
            int capacity = storage.Length <= int.MaxValue / 2 ? storage.Length * 2 : storage.Length;
            Array.Resize(ref storage, Math.Max(capacity, length));
        }
    }
}
