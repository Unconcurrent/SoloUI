using System.Drawing;
using System.Runtime.CompilerServices;

namespace SoloUI;

public abstract partial class Control
{
    // Scrolled subtrees can have an absolute displacement beyond PointF's single-pixel precision.
    // Keep the parent origin in physical pixels so a descendant near the viewport can cancel the large offset.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private Rectangle PlaceScrolledBounds(RectangleF bounds, float scale, (long X, long Y) scroll)
    {
        var origin = _parent?._layoutPhysicalOrigin ?? default;
        // Keep ordinary scrolls in native integer arithmetic, retaining the wide path for distant content.
        if (origin.X is >= int.MinValue and <= int.MaxValue && origin.Y is >= int.MinValue and <= int.MaxValue &&
            scroll.X is >= int.MinValue and <= int.MaxValue && scroll.Y is >= int.MinValue and <= int.MaxValue &&
            TryPlaceScrolled(bounds, scale, origin, scroll, out var placed)) { return placed; }
        var edges = ScrolledEdges(bounds, scale, origin, scroll);
        var (left, top, right, bottom) = edges;
        var width = (Int128)right - left;
        var height = (Int128)bottom - top;
        _layoutPhysicalOrigin = (left, top);
        _absoluteLogicalOrigin = new((float)(left / (double)scale), (float)(top / (double)scale));
        _bounds = new((float)((double)((Int128)left - origin.X) / scale), (float)((double)((Int128)top - origin.Y) / scale),
            (float)((double)width / scale), (float)((double)height / scale));

        if (TryScrolledRectangle(edges, out var rectangle)) { return rectangle; }

        // Only the representable paint and hit-test bounds are clipped. Children still use the wide origin and layout size.
        Rectangle clip = _parent?.PhysicalBounds ?? Rectangle.Empty;
        return Rectangle.FromLTRB((int)Math.Clamp(left, clip.Left, clip.Right), (int)Math.Clamp(top, clip.Top, clip.Bottom),
            (int)Math.Clamp(right, clip.Left, clip.Right), (int)Math.Clamp(bottom, clip.Top, clip.Bottom));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool TryPlaceScrolled(RectangleF bounds, double scale, (long X, long Y) origin, (long X, long Y) scroll,
        out Rectangle placed)
    {
        double left = bounds.X * scale, top = bounds.Y * scale;
        double right = ((double)bounds.X + bounds.Width) * scale, bottom = ((double)bounds.Y + bounds.Height) * scale;
        placed = default;
        if (!(left >= int.MinValue && right <= int.MaxValue && top >= int.MinValue && bottom <= int.MaxValue &&
              left <= right && top <= bottom)) { return false; }
        long x = origin.X - scroll.X + (long)LayoutRounding.NearestPhysical(left);
        long y = origin.Y - scroll.Y + (long)LayoutRounding.NearestPhysical(top);
        long r = origin.X - scroll.X + (long)LayoutRounding.NearestPhysical(right);
        long b = origin.Y - scroll.Y + (long)LayoutRounding.NearestPhysical(bottom);
        if (x < int.MinValue || r > int.MaxValue || y < int.MinValue || b > int.MaxValue ||
            r - x > int.MaxValue || b - y > int.MaxValue) { return false; }
        placed = Rectangle.FromLTRB((int)x, (int)y, (int)r, (int)b);
        _layoutPhysicalOrigin = (x, y);
        _absoluteLogicalOrigin = new((float)(x / scale), (float)(y / scale));
        _bounds = new((float)((x - origin.X) / scale), (float)((y - origin.Y) / scale),
            (float)(placed.Width / scale), (float)(placed.Height / scale));
        return true;
    }

    private static (long Left, long Top, long Right, long Bottom) ScrolledEdges(RectangleF bounds, float scale,
        (long X, long Y) origin, (long X, long Y) scroll)
    {
        var x = (Int128)origin.X - scroll.X;
        var y = (Int128)origin.Y - scroll.Y;
        return (LayoutRounding.ScrolledEdge(bounds.X, 0, scale, x), LayoutRounding.ScrolledEdge(bounds.Y, 0, scale, y),
            LayoutRounding.ScrolledEdge(bounds.X, bounds.Width, scale, x), LayoutRounding.ScrolledEdge(bounds.Y, bounds.Height, scale, y));
    }

    private static bool TryScrolledRectangle((long Left, long Top, long Right, long Bottom) edges, out Rectangle rectangle)
    {
        var (left, top, right, bottom) = edges;
        if (left < int.MinValue || top < int.MinValue || right > int.MaxValue || bottom > int.MaxValue ||
            (Int128)right - left > int.MaxValue || (Int128)bottom - top > int.MaxValue)
        {
            rectangle = default;
            return false;
        }
        rectangle = Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
        return true;
    }
}
