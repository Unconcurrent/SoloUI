using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private readonly MacPixelBuffer[] _buffers = [new(), new(), new()];
    private readonly DamageRegion _repair = new(64);
    private readonly DamageRegion _translated = new(64);
    private int _presented = -1;
    private int _acquired = -1;
    private PresentationTracker? _rasterTracker;
    private RasterPixels _raster;
    private bool _rasterDirty;
    private float _rasterScale;
    // IOSurface has no release callback. A stalled frame rechecks availability on the run loop.
    private long _bufferRetry = long.MaxValue;

    public int BufferCount => _buffers.Length;
    internal long BufferRetry => _shown ? _bufferRetry : long.MaxValue;

    public bool TryAcquireRaster(PresentationTracker tracker, out RasterPixels pixels)
    {
        pixels = default;
        if (_disposed || !_shown || _acquired >= 0) { return false; }
        if (_configuration.PixelSize != tracker.PixelSize)
        {
            ScheduleBufferRetry();
            return false;
        }
        for (int index = 0; index < _buffers.Length; index++)
        {
            // The model layer may still hold the current surface before the render server claims it.
            if (index == _presented) { continue; }
            var buffer = _buffers[index];
            if (buffer.Generation != tracker.Generation)
            {
                tracker.InvalidateBuffer(index);
                if (!buffer.Create(tracker.PixelSize, tracker.Generation, _colorSpace)) { continue; }
            }
            else if (buffer.InUse) { continue; }
            if (!buffer.TryLock(readOnly: false, out pixels)) { continue; }
            _acquired = index;
            _rasterTracker = tracker;
            _raster = pixels;
            _rasterScale = _configuration.Scale;
            return true;
        }
        ScheduleBufferRetry();
        return false;
    }

    private void ScheduleBufferRetry()
    {
        if (_shown && !_disposed && _bufferRetry == long.MaxValue)
        {
            _bufferRetry = Platform.Time.GetTimestamp() + Math.Max(1, Platform.Time.TimestampFrequency / 60);
        }
    }

    public void PrepareRaster(DamageRegion paint, ReadOnlySpan<RasterScroll> scrolls)
    {
        var tracker = _rasterTracker ?? throw new InvalidOperationException("No acquired AppKit raster.");
        _rasterDirty = true;
        _repair.Clear();
        foreach (var stale in tracker.PendingDamage(_acquired)) { _repair.Add(stale); }
        if (!_repair.TrySubtract(paint.Rectangles.Span))
        {
            RepaintAll(paint);
            return;
        }
        foreach (var scroll in scrolls)
        {
            if (_repair.TrySubtract(scroll.Destination)) { continue; }
            RepaintAll(paint);
            return;
        }
        if ((!_repair.IsEmpty || !scrolls.IsEmpty) && !CopyPrevious(tracker.Generation, paint, scrolls))
        {
            RepaintAll(paint);
            return;
        }

        _raster.Clear(paint.Rectangles.Span);
    }

    private bool CopyPrevious(int generation, DamageRegion paint, ReadOnlySpan<RasterScroll> scrolls)
    {
        if (_presented < 0) { return false; }
        var previous = _buffers[_presented];
        if (previous.Generation != generation || !previous.TryLock(readOnly: true, out var source)) { return false; }
        bool unlocked;
        try
        {
            var bytes = source.Bytes;
            foreach (var scroll in scrolls)
            {
                _translated.Set(scroll.Destination);
                if (!_translated.TrySubtract(paint.Rectangles.Span)) { return false; }
                foreach (var destination in _translated.Rectangles.Span)
                {
                    var origin = destination;
                    origin.Offset(-scroll.Offset.X, -scroll.Offset.Y);
                    _raster.CopyFrom(bytes, source.Stride, origin, destination.Location);
                }
            }
            foreach (var rect in _repair.Rectangles.Span) { _raster.CopyFrom(bytes, source.Stride, rect, rect.Location); }
        }
        finally { unlocked = previous.Unlock(); }
        return unlocked;
    }

    private void RepaintAll(DamageRegion paint)
    {
        paint.Set(new Rectangle(System.Drawing.Point.Empty, _raster.Size));
        _raster.Clear(paint.Rectangles.Span);
    }

    protected void SetRasterCornerRadius(float radius, bool clipsBackdrop)
    {
        using var pool = new MacAutoreleasePool();
        Send(_transaction, Selector("begin"));
        Send(_transaction, Selector("setDisableActions:"), (byte)1);
        if (clipsBackdrop)
        {
            nint container = Get(NativeWindow, Selector("contentView"));
            Send(container, Selector("setWantsLayer:"), (byte)1);
            ClipLayer(Get(container, Selector("layer")), radius);
        }
        ClipLayer(_layer, radius);
        Send(_transaction, Selector("commit"));
    }

    private static void ClipLayer(nint layer, float radius)
    {
        Send(layer, Selector("setCornerRadius:"), (double)radius);
        Send(layer, Selector("setMasksToBounds:"), radius > 0 ? (byte)1 : (byte)0);
    }

    public bool TryPublishRaster()
    {
        if (_rasterTracker is not { } tracker || _disposed || !_shown || _configuration.PixelSize != _raster.Size
            || _configuration.Scale != _rasterScale)
        {
            ScheduleBufferRetry();
            return false;
        }
        var buffer = _buffers[_acquired];
        if (buffer.Generation != tracker.Generation || !buffer.Unlock())
        {
            ScheduleBufferRetry();
            return false;
        }

        using var pool = new MacAutoreleasePool();
        Send(_transaction, Selector("begin"));
        Send(_transaction, Selector("setDisableActions:"), (byte)1);
        Send(_layer, Selector("setContentsScale:"), (double)_configuration.Scale);
        Send(_layer, Selector("setContents:"), buffer.Surface);
        ApplyWebViewPlacements();
        Send(_transaction, Selector("commit"));
        // Each submission changes the layer's contents object, even when rotating among reused surfaces.
        _presented = _acquired;
        _bufferRetry = long.MaxValue;
        tracker.MarkPresented(_acquired);
        ClearRaster();
        foreach (var slot in _buffers)
        {
            if (slot.Generation != tracker.Generation) { slot.Dispose(); }
        }
        return true;
    }

    public void CancelRaster()
    {
        if (_rasterTracker is not { } tracker) { return; }
        var buffer = _buffers[_acquired];
        if (_rasterDirty) { tracker.InvalidateBuffer(_acquired); }
        if (!buffer.Unlock() || buffer.Generation == 0 || _disposed) { buffer.Dispose(); }
        ClearRaster();
    }

    private void ClearRaster()
    {
        _acquired = -1;
        _raster = default;
        _rasterTracker = null;
        _rasterDirty = false;
    }

    // The explicit Designer camera still samples its offscreen image for the zoomed view.
    public bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        if (!TryAcquireRaster(presentation, out var raster)) { return false; }
        try
        {
            _rasterDirty = true;
            int sourceStride = presentation.PixelSize.Width * 4;
            foreach (var rect in presentation.PendingDamage(_acquired))
            {
                raster.CopyFrom(pixels, sourceStride, rect, rect.Location);
            }
            if (TryPublishRaster()) { return true; }
        }
        finally { CancelRaster(); }
        ScheduleBufferRetry();
        return false;
    }

    private void DisposeRasterBuffers()
    {
        for (int index = 0; index < _buffers.Length; index++)
        {
            // A user paint can close its window. The frame still owns the active borrow until its finally.
            if (index != _acquired) { _buffers[index].Dispose(); }
        }
    }
}
