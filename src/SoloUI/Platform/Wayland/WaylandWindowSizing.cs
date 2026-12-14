using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

// Native integer geometry only. Preferred content sizing and the default window
// size belong to the core, before it sends WindowOptions to the backend.
internal static class WaylandWindowSizing
{
    internal static void ValidateRequested(SizeF size)
    {
        if (!(size.Width > 0 && size.Height > 0 && float.IsFinite(size.Width) && float.IsFinite(size.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "The core must supply a positive finite requested window size.");
        }
    }

    internal static void ValidateLimits(SizeF minimum, SizeF maximum)
    {
        if (!ValidLimit(minimum))
        {
            throw new ArgumentOutOfRangeException(nameof(minimum), "Minimum dimensions must be finite and nonnegative.");
        }

        if (!ValidLimit(maximum))
        {
            throw new ArgumentOutOfRangeException(nameof(maximum), "Maximum dimensions must be finite and nonnegative.");
        }
    }

    internal static Size Requested(SizeF requested, SizeF minimum, SizeF maximum) => new(
        Clamp(requested.Width, minimum.Width, maximum.Width), Clamp(requested.Height, minimum.Height, maximum.Height));

    internal static (Size Minimum, Size Maximum) Limits(SizeF minimum, SizeF maximum)
    {
        var width = DimensionLimits(minimum.Width, maximum.Width);
        var height = DimensionLimits(minimum.Height, maximum.Height);
        return (new Size(width.Minimum, height.Minimum), new Size(width.Maximum, height.Maximum));
    }

    internal static Size Pixels(Size logical, float scale) => new(
        Math.Max(1, PixelGeometry.RoundEdge(logical.Width * (double)scale)),
        Math.Max(1, PixelGeometry.RoundEdge(logical.Height * (double)scale)));

    private static int Clamp(float requested, float minimum, float maximum)
    {
        var limits = DimensionLimits(minimum, maximum);
        int upper = limits.Maximum == 0 ? int.MaxValue : limits.Maximum;
        return Math.Clamp(PixelGeometry.RoundEdge(requested), Math.Max(1, limits.Minimum), upper);
    }

    private static (int Minimum, int Maximum) DimensionLimits(float minimum, float maximum)
    {
        int lower = (int)Math.Min(int.MaxValue, Math.Ceiling(minimum));
        int upper = (int)Math.Min(int.MaxValue, Math.Floor(maximum));
        if (maximum > 0 && upper < Math.Max(1, lower))
        {
            // Native geometry is positive and integral. When no size fits, the
            // rounded-up minimum wins at creation and later limit updates alike.
            lower = Math.Max(1, lower);
            upper = lower;
        }

        return (lower, upper);
    }

    private static bool ValidLimit(SizeF size) =>
        size.Width >= 0 && size.Height >= 0 && float.IsFinite(size.Width) && float.IsFinite(size.Height);
}
