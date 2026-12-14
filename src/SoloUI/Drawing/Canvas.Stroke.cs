using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    /// <summary>Draws a centered antialiased stroke, blending its complete outline once.</summary>
    /// <param name="path">Reusable logical geometry; drawing does not change it.</param>
    /// <param name="color">The straight-alpha encoded-sRGB stroke colour.</param>
    /// <param name="width">Nonnegative finite logical thickness; zero draws nothing.</param>
    /// <param name="cap">The cap of open figures and degenerate drawing subpaths. A bare move has no stroke.</param>
    /// <param name="join">The corner shape. Miter joins fall back to bevel beyond a limit of four.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside its paint scope.</exception>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The width, cap or join is invalid.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    public void DrawPath(DrawingPath path, Color color, float width = 1, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(path);
        ValidatePathStroke(width, cap, join);
        uint pixel = PixelOperations.Premultiply(color);
        if (width != 0 && pixel >> 24 != 0)
        {
            _paths.Stroke(this, path, _origin, _scale, pixel, (double)width * _scale, cap, join);
        }
    }

    internal void DrawPhysicalPath(DrawingPath path, in PhysicalPoint origin, int width, Color color)
    {
        EnsurePainting();
        uint pixel = PixelOperations.Premultiply(color);
        if (pixel >> 24 != 0) { _paths.Stroke(this, path, origin, 1, pixel, width, LineCap.Butt, LineJoin.Miter); }
    }

    /// <summary>Draws a centered line with flat ends; axis-aligned lines snap to whole physical pixels.</summary>
    /// <param name="start">The finite logical start point.</param>
    /// <param name="end">The finite logical endpoint.</param>
    /// <param name="color">The straight-alpha encoded-sRGB stroke colour.</param>
    /// <param name="width">Nonnegative finite logical thickness; zero draws nothing.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside its paint scope.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A point or width is invalid.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    public void DrawLine(PointF start, PointF end, Color color, float width = 1)
    {
        EnsurePainting();
        ValidateLine(start, end, width);
        uint pixel = PixelOperations.Premultiply(color);
        if (width == 0 || pixel >> 24 == 0 || start == end) { return; }
        DevicePoint a = new((double)start.X * _scale, (double)start.Y * _scale);
        DevicePoint b = new((double)end.X * _scale, (double)end.Y * _scale);
        double physicalWidth = (double)width * _scale;
        if (start.X == end.X || start.Y == end.Y)
        {
            var origin = _origin;
            if (origin.IsWide)
            {
                a = origin.Add(a);
                b = origin.Add(b);
                origin = default;
            }

            double thickness = Math.Max(1, LayoutRounding.NearestPhysical(physicalWidth));
            double shift = thickness % 2 == 1 ? 0.5 : 0;
            bool horizontal = start.Y == end.Y;
            double center = LayoutRounding.NearestPhysical((horizontal ? a.Y : a.X) - shift) + shift;
            double first = LayoutRounding.NearestPhysical(horizontal ? Math.Min(a.X, b.X) : Math.Min(a.Y, b.Y));
            double last = LayoutRounding.NearestPhysical(horizontal ? Math.Max(a.X, b.X) : Math.Max(a.Y, b.Y));
            double near = center - (thickness / 2);
            double far = center + (thickness / 2);
            FillEdges(LayoutRounding.RoundPhysical(origin.AddX(horizontal ? first : near)),
                LayoutRounding.RoundPhysical(origin.AddY(horizontal ? near : first)),
                LayoutRounding.RoundPhysical(origin.AddX(horizontal ? last : far)),
                LayoutRounding.RoundPhysical(origin.AddY(horizontal ? far : last)), pixel);
            return;
        }

        _paths.StrokeLine(this, a, b, pixel, physicalWidth);
    }

    internal static void ValidateStrokeWidth(float width)
    {
        if (width < 0 || !float.IsFinite(width)) { throw new ArgumentOutOfRangeException(nameof(width)); }
    }

    internal static void ValidatePathStroke(float width, LineCap cap, LineJoin join)
    {
        ValidateStrokeWidth(width);
        if (cap is not (LineCap.Butt or LineCap.Round or LineCap.Square)) { throw new ArgumentOutOfRangeException(nameof(cap)); }
        if (join is not (LineJoin.Miter or LineJoin.Round or LineJoin.Bevel)) { throw new ArgumentOutOfRangeException(nameof(join)); }
    }

    internal static void ValidateLine(PointF start, PointF end, float width)
    {
        if (!float.IsFinite(start.X) || !float.IsFinite(start.Y)) { throw new ArgumentOutOfRangeException(nameof(start)); }
        if (!float.IsFinite(end.X) || !float.IsFinite(end.Y)) { throw new ArgumentOutOfRangeException(nameof(end)); }
        ValidateStrokeWidth(width);
    }
}
