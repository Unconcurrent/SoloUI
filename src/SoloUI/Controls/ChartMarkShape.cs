using System.Drawing;

namespace SoloUI.Controls;

internal static class ChartMarkShape
{
    internal static bool Intersects(in RectangleF plot, in RectangleF footprint, in PointF center, float radius, ChartMarker marker)
    {
        if (footprint.Width <= 0 || footprint.Height <= 0) { return false; }
        var nearest = Nearest(in plot, in center);
        return marker switch
        {
            ChartMarker.Circle => SquaredDistance(in center, in nearest) < (double)radius * radius,
            ChartMarker.Diamond => Math.Abs(center.X - nearest.X) + Math.Abs(center.Y - nearest.Y) < radius,
            ChartMarker.Triangle => TriangleIntersects(in footprint, in center, radius),
            _ => true,
        };
    }

    internal static bool StrokeIntersects(in RectangleF plot, in PointF first, in PointF last, float radius)
    {
        var a = first;
        var b = last;
        if (ChartHitGrid.Clip(in plot, ref a, ref b)) { return true; }
        double squared = (double)radius * radius;
        return SquaredDistance(in first, Nearest(in plot, in first)) < squared
            || SquaredDistance(in last, Nearest(in plot, in last)) < squared
            || SegmentDistanceSquared(new(plot.Left, plot.Top), in first, in last) < squared
            || SegmentDistanceSquared(new(plot.Right, plot.Top), in first, in last) < squared
            || SegmentDistanceSquared(new(plot.Left, plot.Bottom), in first, in last) < squared
            || SegmentDistanceSquared(new(plot.Right, plot.Bottom), in first, in last) < squared;
    }

    internal static double MarkerDistanceSquared(in PointF point, in PointF center, float radius, ChartMarker marker)
    {
        double x = Math.Abs((double)point.X - center.X);
        double y = (double)point.Y - center.Y;
        switch (marker)
        {
            case ChartMarker.Circle:
                double distance = Math.Max(0, Math.Sqrt((x * x) + (y * y)) - radius);
                return distance * distance;
            case ChartMarker.Diamond:
                double vertical = Math.Abs(y);
                if (x + vertical <= radius) { return 0; }
                return SegmentDistanceSquared(new((float)x, (float)vertical), new(radius, 0), new(0, radius));
            case ChartMarker.Triangle:
                if (y >= -radius && y <= radius && x <= (y + radius) / 2) { return 0; }
                return Math.Min(
                    SegmentDistanceSquared(new((float)x, (float)y), new(0, -radius), new(radius, radius)),
                    SegmentDistanceSquared(new((float)x, (float)y), new(0, radius), new(radius, radius)));
            default:
                x = Math.Max(0, x - radius);
                y = Math.Max(0, Math.Abs(y) - radius);
                return (x * x) + (y * y);
        }
    }

    internal static double SegmentDistanceSquared(in PointF point, in PointF first, in PointF last)
    {
        double dx = (double)last.X - first.X;
        double dy = (double)last.Y - first.Y;
        double length = (dx * dx) + (dy * dy);
        double x = (double)point.X - first.X;
        double y = (double)point.Y - first.Y;
        double t = length > 0 ? Math.Clamp(((x * dx) + (y * dy)) / length, 0, 1) : 0;
        x -= t * dx;
        y -= t * dy;
        return (x * x) + (y * y);
    }

    internal static double SquaredDistance(in PointF first, in PointF last)
    {
        double x = (double)last.X - first.X;
        double y = (double)last.Y - first.Y;
        return (x * x) + (y * y);
    }

    private static bool TriangleIntersects(in RectangleF footprint, in PointF center, float radius)
    {
        float halfWidth = (footprint.Bottom - (center.Y - radius)) / 2;
        return footprint.Left < center.X + halfWidth && footprint.Right > center.X - halfWidth;
    }

    private static PointF Nearest(in RectangleF bounds, in PointF point) =>
        new(Math.Clamp(point.X, bounds.Left, bounds.Right), Math.Clamp(point.Y, bounds.Top, bounds.Bottom));
}
