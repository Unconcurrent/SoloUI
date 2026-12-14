using System.Drawing;
using System.Numerics;
using OneFont;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed class GlyphMaskCache
{
    internal const int HorizontalPhases = 8;
    private readonly TextLruCache<Key, GlyphMask> _cache;
    private readonly PathRasterizer _rasterizer = new();
    private readonly DrawingPath _path = new();
    private readonly GlyphPathSink _sink;

    internal GlyphMaskCache(int maximumEntries = 8192, long maximumBytes = 16 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumEntries);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        _cache = new(maximumEntries, maximumBytes, static () => new());
        _sink = new(_path);
    }

    internal TextLruCache<Key, GlyphMask>.Lease Acquire(FontFace face, int glyphId, double physicalSize,
        int horizontalPhase, float verticalPhase = 0)
    {
        if (!(physicalSize > 0) || !double.IsFinite(physicalSize)) { throw new ArgumentOutOfRangeException(nameof(physicalSize)); }
        if ((uint)horizontalPhase >= HorizontalPhases) { throw new ArgumentOutOfRangeException(nameof(horizontalPhase)); }
        if (!float.IsFinite(verticalPhase) || verticalPhase < 0 || verticalPhase >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(verticalPhase));
        }

        Key key = new(face, glyphId, physicalSize, horizontalPhase, verticalPhase);
        if (_cache.TryAcquire(key, out var cached)) { return cached; }
        var lease = _cache.AcquireForBuild(key);
        bool complete = false;
        try
        {
            Build(key, lease.Value);
            _cache.Publish(key, lease, lease.Value.CapacityBytes);
            complete = true;
            return lease;
        }
        finally
        {
            if (!complete) { lease.Dispose(); }
        }
    }

    private void Build(Key key, GlyphMask destination)
    {
        GlyphOutline outline = key.Face.GetOutline(key.GlyphId);
        if (outline.IsEmpty) { destination.Prepare(0, 0, 0, 0); return; }
        double unit = key.PhysicalSize / key.Face.UnitsPerEm;
        double x = (double)key.HorizontalPhase / HorizontalPhases;
        var box = outline.ControlBox();
        double left = Math.Floor((box.MinX * unit) + x);
        double top = Math.Floor((-box.MaxY * unit) + key.VerticalPhase);
        double right = Math.Ceiling((box.MaxX * unit) + x);
        double bottom = Math.Ceiling((-box.MinY * unit) + key.VerticalPhase);
        if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue
            || right - left > int.MaxValue || bottom - top > int.MaxValue || (right - left) * (bottom - top) > 1024 * 1024)
        {
            destination.PrepareVector();
            return;
        }

        destination.Prepare((int)(right - left), (int)(bottom - top), (int)left, (int)top);
        _path.Clear();
        outline.Write(_sink, new Matrix3x2((float)unit, 0, 0, (float)-unit,
            (float)(x - left), (float)(key.VerticalPhase - top)));
        _rasterizer.FillMask(_path, Point.Empty, 1, destination.Width, destination.Height, destination.WritablePixels);
    }

    internal readonly record struct Key(FontFace Face, int GlyphId, double PhysicalSize, int HorizontalPhase, float VerticalPhase);
}
