using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Platform;

namespace SoloUI.Drawing;

/// <summary>Draws immediately into the current paint region using logical coordinates.</summary>
/// <remarks>The framework lends a canvas during painting. Retaining it does not extend its lifetime.</remarks>
public sealed partial class Canvas
{
    private readonly Bitmap? _target;
    internal bool StraightRgba { get; set; }
    private readonly Size _size;
    private RasterPixels _raster;
    private int TargetStride => _target?.Stride ?? _raster.Stride;
    private Span<byte> TargetPixels => ExportCapture is { } capture
        ? throw capture.Unsupported("This drawing operation requires a raster target.")
        : _target is { } bitmap ? bitmap.WritablePixels : _raster.Bytes;
    private readonly PathRasterizer _paths = new();
    private ReadOnlyMemory<Rectangle> _damage;
    private Rectangle _clip;
    private PhysicalPoint _origin;
    private float _scale;
    private bool _painting;
    private long _generation;
    private long _nextScope;
    private ClipState[] _scopes = new ClipState[8];
    private int _scopeCount;

    internal Canvas(Bitmap target)
    {
        _target = target;
        _size = new Size(target.Width, target.Height);
    }

    /// <summary>Creates a canvas over <paramref name="target"/> that draws text with its surface's renderer.</summary>
    internal Canvas(Bitmap target, Text.TextRenderer text)
        : this(target) => Text = text;

    internal Canvas(Size size, Text.TextRenderer? text)
    {
        _size = size;
        Text = text;
    }

    internal void SetRaster(RasterPixels raster) => _raster = raster;

    /// <summary>Gets the text renderer of the surface this canvas paints, or null for a canvas made only for raster drawing.</summary>
    internal Text.TextRenderer? Text { get; }
    internal Theme? ProjectedTheme { get; init; }
    internal Export.PageCapture? ExportCapture { get; init; }
    internal Rectangle ExportBounds => PdfObservation?.ObservationBounds is { } observed
        ? Rectangle.Intersect(RasterBounds, observed) : RasterBounds;

    internal PhysicalPoint PhysicalOrigin => _origin;
    internal float Scale => _scale;
    internal ReadOnlySpan<Rectangle> PaintDamage => _damage.Span;

    internal Rectangle RasterBounds
    {
        get
        {
            Rectangle bounds = Rectangle.Empty;
            bool found = false;
            foreach (Rectangle damage in _damage.Span)
            {
                Rectangle region = Rectangle.Intersect(_clip, damage);
                if (region.Width <= 0 || region.Height <= 0) { continue; }
                bounds = found ? Rectangle.Union(bounds, region) : region;
                found = true;
            }

            return bounds;
        }
    }

    internal void BeginPaint(Point origin, float scale, ReadOnlyMemory<Rectangle> damage) =>
        BeginPaintAt(new PhysicalPoint(origin.X, origin.Y), scale, damage);

    internal void BeginPaintAt(PhysicalPoint origin, float scale, ReadOnlyMemory<Rectangle> damage)
    {
        if (_painting)
        {
            throw new InvalidOperationException("The canvas is already painting.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        if (!float.IsFinite(scale))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        if (_target is { } bitmap) { bitmap.VerifyAlive(); }
        else if (_raster.IsEmpty && ExportCapture is null)
        {
            throw new InvalidOperationException("The canvas has no acquired raster target.");
        }
        _origin = origin;
        _scale = scale;
        _damage = damage;
        _clip = new Rectangle(Point.Empty, _size);
        _generation++;
        _painting = true;
    }

    internal void EndPaint()
    {
        EnsurePainting();
        if (_scopeCount != 0)
        {
            throw new InvalidOperationException("All clip scopes must be disposed before painting ends.");
        }

        _damage = default;
        _painting = false;
    }

    // An exception boundary must invalidate a borrowed canvas even when user code abandoned an open scope.
    internal void AbortPaint()
    {
        _damage = default;
        _scopeCount = 0;
        _painting = false;
    }

    /// <summary>Fills a rectangle whose edges snap to the nearest physical pixel edges.</summary>
    public void FillRectangle(in RectangleF bounds, in Color color)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        FillPhysical(Snap(bounds), PixelOperations.Premultiply(color));
    }

    internal void FillPhysicalRectangle(in Rectangle bounds, in Color color)
    {
        EnsurePainting();
        FillPhysical(bounds, PixelOperations.Premultiply(color));
    }

    /// <summary>Draws a pixel-snapped border entirely inside the given rectangle.</summary>
    /// <param name="bounds">The outer rectangle in logical units.</param>
    /// <param name="color">The straight-alpha encoded-sRGB stroke colour.</param>
    /// <param name="width">Nonnegative finite stroke thickness in logical units; zero draws nothing.</param>
    public void DrawRectangle(RectangleF bounds, Color color, float width = 1)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        if (!float.IsFinite(width))
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        uint pixel = PixelOperations.Premultiply(color);
        if (width == 0 || bounds.Width == 0 || bounds.Height == 0)
        {
            return;
        }

        var (left, top, right, bottom) = PixelGeometry.RoundBounds(bounds, _origin, _scale);
        int thickness = Math.Max(1, PixelGeometry.RoundEdge((double)width * _scale));
        if ((2L * thickness) >= Math.Min((long)right - left, (long)bottom - top))
        {
            FillPhysical(Snap(bounds), pixel);
            return;
        }

        FillEdges(left, top, right, top + thickness, pixel);
        FillEdges(left, bottom - thickness, right, bottom, pixel);
        FillEdges(left, top + thickness, left + thickness, bottom - thickness, pixel);
        FillEdges(right - thickness, top + thickness, right, bottom - thickness, pixel);
    }

    /// <summary>Fills a path with grayscale antialiasing, implicitly closing each open figure.</summary>
    public void FillPath(DrawingPath path, Color color) => FillPath(path, color, FillRule.NonZero);

    /// <summary>Fills a path using the specified winding rule, implicitly closing each open figure.</summary>
    /// <param name="path">Reusable geometry in logical units; drawing does not change it.</param>
    /// <param name="color">The straight-alpha encoded-sRGB fill colour.</param>
    /// <param name="fillRule">The winding rule used for holes and intersecting figures.</param>
    public void FillPath(DrawingPath path, Color color, FillRule fillRule)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(path);
        if (fillRule is not (FillRule.NonZero or FillRule.EvenOdd))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule));
        }

        uint pixel = PixelOperations.Premultiply(color);
        if (pixel >> 24 != 0) { _paths.Fill(this, path, pixel, fillRule); }
    }

    /// <summary>Intersects the current clip with a logical rectangle until the returned scope is disposed.</summary>
    /// <remarks>
    /// Edges use nearest-pixel rounding, with midpoint ties toward positive infinity. Dispose scopes once in LIFO order.
    /// </remarks>
    public ClipScope Clip(in RectangleF bounds)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        return ClipPhysical(Snap(bounds));
    }

    internal ClipScope ClipPhysical(in Rectangle bounds)
    {
        EnsurePainting();
        if (_scopeCount == _scopes.Length)
        {
            Array.Resize(ref _scopes, checked(_scopes.Length * 2));
        }

        long identity = ++_nextScope;
        _scopes[_scopeCount++] = new ClipState(_clip, _origin, identity);
        _clip = Rectangle.Intersect(_clip, bounds);
        return new ClipScope(this, _generation, identity, _scopeCount);
    }

    internal ClipScope ClipAt(in RectangleF bounds)
    {
        var scope = Clip(bounds);
        _origin = new(LayoutRounding.ScrolledEdge(bounds.X, 0, _scale, _origin.X),
            LayoutRounding.ScrolledEdge(bounds.Y, 0, _scale, _origin.Y));
        return scope;
    }

    internal ClipScope ClipAtPhysical(in Rectangle bounds)
    {
        var scope = ClipPhysical(bounds);
        _origin = new(bounds.X, bounds.Y);
        return scope;
    }

    internal void RestoreClip(long generation, long identity, int depth)
    {
        EnsurePainting();
        if (generation != _generation || depth != _scopeCount || _scopeCount == 0
            || _scopes[_scopeCount - 1].Identity != identity)
        {
            throw new InvalidOperationException("Clip scopes must be disposed exactly once in LIFO order during their paint.");
        }

        var state = _scopes[--_scopeCount];
        _clip = state.Bounds;
        _origin = state.Origin;
    }

    internal bool IntersectsPaint(in RectangleF bounds)
    {
        var area = Rectangle.Intersect(Snap(bounds), _clip);
        if (area.Width <= 0 || area.Height <= 0) { return false; }
        foreach (var damage in _damage.Span)
        {
            if (damage.IntersectsWith(area)) { return true; }
        }
        return false;
    }

    internal Rectangle Snap(in RectangleF bounds) => PixelGeometry.Snap(bounds, _origin, _scale, _size.Width, _size.Height);

    private void FillEdges(int left, int top, int right, int bottom, uint color)
    {
        left = Math.Clamp(left, 0, _size.Width);
        right = Math.Clamp(right, 0, _size.Width);
        top = Math.Clamp(top, 0, _size.Height);
        bottom = Math.Clamp(bottom, 0, _size.Height);
        FillPhysical(Rectangle.FromLTRB(left, top, right, bottom), color);
    }

    internal void ClearRectangle(in RectangleF bounds)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        FillPhysical(Snap(bounds), 0, clear: true);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void FillPhysical(in Rectangle rectangle, uint color, bool clear = false)
    {
        var bounds = Rectangle.Intersect(rectangle, _clip);
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 || (!clear && color >> 24 == 0))
        {
            return;
        }

        if (ExportTarget is { } capture)
        {
            Rectangle captured = PdfObservation?.ObservationBounds is { } observed ? Rectangle.Intersect(bounds, observed) : bounds;
            if (captured.Width > 0 && captured.Height > 0)
            {
                if (clear) { capture.CannotRecord("A vector export cannot erase the preceding content."); }
                else { capture.Fill(captured, color); }
            }
            if (ExportCapture is not null) { return; }
        }

        Span<byte> pixels = TargetPixels;
        foreach (Rectangle damage in _damage.Span)
        {
            Rectangle region = Rectangle.Intersect(bounds, damage);
            if (region.Width <= 0 || region.Height <= 0)
            {
                continue;
            }

            int stride = TargetStride;
            int offset = (region.Y * stride) + (region.X * 4);
            int length = region.Width * 4;
            if (length == stride)
            {
                var contiguous = pixels.Slice(offset, length * region.Height);
                if (clear) { contiguous.Clear(); }
                else { PixelOperations.FillTarget(contiguous, color, StraightRgba); }
                continue;
            }
            // Opaque rows replace every destination pixel. Reuse the encoded row for wide fills.
            if (!clear && color >> 24 == 255 && length >= 64 && region.Height > 1)
            {
                var row = pixels.Slice(offset, length);
                PixelOperations.FillTarget(row, color, StraightRgba);
                for (int y = 1; y < region.Height; y++)
                {
                    offset += stride;
                    row.CopyTo(pixels.Slice(offset, length));
                }
                continue;
            }
            for (int y = 0; y < region.Height; y++)
            {
                if (clear) { pixels.Slice(offset, length).Clear(); }
                else { PixelOperations.FillTarget(pixels.Slice(offset, length), color, StraightRgba); }
                offset += stride;
            }
        }
    }

    internal void EnsurePainting()
    {
        if (!_painting)
        {
            throw new InvalidOperationException("The canvas is valid only during painting.");
        }
    }

    private readonly record struct ClipState(Rectangle Bounds, PhysicalPoint Origin, long Identity);
}
