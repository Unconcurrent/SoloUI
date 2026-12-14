using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

internal readonly record struct ArtworkMark(Icon? Icon, RectangleF Bounds, Color Ink)
{
    internal void Paint(Canvas canvas, bool glow = false)
    {
        if (Icon is not { } icon) { return; }
        if (glow)
        {
            PaintGlowLayer(canvas, icon, Bounds, 2, Color.FromArgb(12, Color.White));
            PaintGlowLayer(canvas, icon, Bounds, 1, Color.FromArgb(27, Color.White));
        }
        canvas.DrawIcon(icon, Bounds, Ink);
    }

    private static void PaintGlowLayer(Canvas canvas, Icon icon, RectangleF glyph, float spread, Color color)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                var shifted = glyph;
                shifted.Offset(x * spread, y * spread);
                canvas.DrawIcon(icon, shifted, color);
            }
        }
    }
}
