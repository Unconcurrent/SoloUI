using System.Drawing;

namespace SoloUI.Drawing;

internal static class PixelGeometry
{
    // Layout and drawing must round a shared edge identically, including negative coordinates.
    internal static int RoundEdge(double coordinate) => LayoutRounding.RoundPhysical(coordinate);

    internal static void Validate(in RectangleF bounds)
    {
        if (!float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y)
            || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height)
            || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Bottom)
            || bounds.Width < 0 || bounds.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Bounds must be finite with nonnegative dimensions.");
        }
    }

    internal static Rectangle Snap(in RectangleF bounds, PhysicalPoint origin, float scale, int width, int height)
    {
        var edges = RoundBounds(bounds, origin, scale);
        int left = Math.Clamp(edges.Left, 0, width);
        int top = Math.Clamp(edges.Top, 0, height);
        int right = Math.Clamp(edges.Right, 0, width);
        int bottom = Math.Clamp(edges.Bottom, 0, height);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    internal static PixelEdges RoundBounds(in RectangleF bounds, PhysicalPoint origin, float scale)
    {
        var (left, top, right, bottom) = ProjectBounds(bounds, origin, scale);
        return new(RoundEdge(left), RoundEdge(top), RoundEdge(right), RoundEdge(bottom));
    }

    internal static (double Left, double Top, double Right, double Bottom) SnapEdges(
        in RectangleF bounds, PhysicalPoint origin, float scale)
    {
        var (left, top, right, bottom) = ProjectBounds(bounds, origin, scale);
        return (LayoutRounding.NearestPhysical(left), LayoutRounding.NearestPhysical(top),
            LayoutRounding.NearestPhysical(right), LayoutRounding.NearestPhysical(bottom));
    }

    private static (double Left, double Top, double Right, double Bottom) ProjectBounds(
        in RectangleF bounds, PhysicalPoint origin, float scale) =>
        (origin.AddX((double)bounds.X * scale), origin.AddY((double)bounds.Y * scale),
            LayoutRounding.TranslatedEdge(bounds.X, bounds.Width, scale, origin.X),
            LayoutRounding.TranslatedEdge(bounds.Y, bounds.Height, scale, origin.Y));
}

internal readonly record struct PixelEdges(int Left, int Top, int Right, int Bottom);
