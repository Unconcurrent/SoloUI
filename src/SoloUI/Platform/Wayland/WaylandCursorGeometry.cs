using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

internal readonly record struct WaylandCursorGeometry(Size ContentSize, Point ContentOffset, Size BufferSize,
    Size SurfaceSize, Point HotSpot, Point PixelHotSpot, int BufferScale, bool UsesViewport)
{
    // Avoid first-use EqualityComparer<T> creation when a prepared native image
    // is selected for the first time after its cold pixel preparation.
    public bool Equals(WaylandCursorGeometry other) => ContentSize == other.ContentSize
        && ContentOffset == other.ContentOffset && BufferSize == other.BufferSize && SurfaceSize == other.SurfaceSize
        && HotSpot == other.HotSpot && PixelHotSpot == other.PixelHotSpot
        && BufferScale == other.BufferScale && UsesViewport == other.UsesViewport;

    public override int GetHashCode() => HashCode.Combine(ContentSize, ContentOffset, BufferSize, SurfaceSize,
        HotSpot, PixelHotSpot, BufferScale, UsesViewport);

    internal static WaylandCursorGeometry Create(SizeF size, PointF hotSpot, float scale, bool viewport)
    {
        WaylandWindowSizing.ValidateRequested(size);
        if (!(hotSpot.X >= 0 && hotSpot.Y >= 0 && hotSpot.X < size.Width && hotSpot.Y < size.Height))
        {
            throw new ArgumentOutOfRangeException(nameof(hotSpot));
        }

        if (!(scale > 0 && float.IsFinite(scale)))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        var content = new Size(Math.Max(1, PixelGeometry.RoundEdge((double)size.Width * scale)),
            Math.Max(1, PixelGeometry.RoundEdge((double)size.Height * scale)));
        var pixelHotSpot = new Point(PixelGeometry.RoundEdge((double)hotSpot.X * scale),
            PixelGeometry.RoundEdge((double)hotSpot.Y * scale));
        return FromPixels(content, pixelHotSpot, scale, viewport);
    }

    internal static WaylandCursorGeometry FromPixels(Size content, Point pixelHotSpot, float scale, bool viewport)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(content.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(content.Height);

        if (!(scale > 0 && float.IsFinite(scale)))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        // fractional-scale-v1 represents scale in units of 1/120. Reducing that
        // ratio lets an integer surface hotspot coincide with an integer pixel.
        long ticks = checked((long)Math.Floor((double)scale * 120 + 0.5));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks, nameof(scale));
        long divisor = GreatestCommonDivisor(ticks, 120);
        long numerator = ticks / divisor;
        long denominator = 120 / divisor;
        if (!viewport && denominator != 1)
        {
            throw new ArgumentException("Fractional cursor geometry needs a viewport.", nameof(scale));
        }

        var x = Axis(content.Width, pixelHotSpot.X, numerator, denominator);
        var y = Axis(content.Height, pixelHotSpot.Y, numerator, denominator);
        return new(content, new Point(x.Padding, y.Padding), new Size(x.Pixels, y.Pixels),
            new Size(x.Units, y.Units), new Point(x.HotSpot, y.HotSpot), pixelHotSpot,
            viewport ? 1 : checked((int)numerator), viewport);
    }

    private static (int Padding, int Pixels, int Units, int HotSpot) Axis(int content, int hotSpot, long numerator, long denominator)
    {
        long units = (hotSpot / numerator + (hotSpot % numerator > 0 ? 1 : 0)) * denominator;
        long physicalHotSpot = units * numerator / denominator;
        long padding = physicalHotSpot - hotSpot;
        long extent = Math.Max(content + padding, physicalHotSpot + 1);
        long pixels = ((extent + numerator - 1) / numerator) * numerator;
        return (checked((int)padding), checked((int)pixels), checked((int)(pixels / numerator * denominator)), checked((int)units));
    }

    private static long GreatestCommonDivisor(long left, long right)
    {
        while (right != 0)
        {
            (left, right) = (right, left % right);
        }

        return left;
    }
}
