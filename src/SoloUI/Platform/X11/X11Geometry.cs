using System.Drawing;

namespace SoloUI.Platform.X11;

internal static class X11Geometry
{
    internal static Size PixelSize(SizeF requested, SizeF minimum, SizeF maximum, float scale) => new(
        Dimension(requested.Width, minimum.Width, maximum.Width, scale),
        Dimension(requested.Height, minimum.Height, maximum.Height, scale));

    internal static int Minimum(float value, float scale) => (int)Math.Clamp(Math.Ceiling((double)value * scale), 1, short.MaxValue);

    internal static int Maximum(float value, float scale) => value > 0
        ? (int)Math.Clamp(Math.Floor((double)value * scale), 1, short.MaxValue) : short.MaxValue;

    private static int Dimension(float requested, float minimum, float maximum, float scale)
    {
        int lower = Minimum(minimum, scale);
        int upper = Math.Max(lower, Maximum(maximum, scale));
        return Math.Clamp(LayoutRounding.PhysicalEdge(requested, scale), lower, upper);
    }
}
