using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private static float SingleUnderlineTop(float top, float height) => (top + height) - 2;
    private static float StrikeTop(float top, float height) => top + (height / 2);

    private static void PaintUnderline(Canvas canvas, in RectangleF box, UnderlineKind kind, Color ink)
    {
        if (kind is UnderlineKind.None or UnderlineKind.Single)
        {
            canvas.FillRectangle(new RectangleF(box.X, SingleUnderlineTop(box.Top, box.Height), box.Width, 1), ink);
            return;
        }

        var snapped = PixelGeometry.RoundBounds(box, canvas.PhysicalOrigin, canvas.Scale);
        int thickness = Math.Clamp(LayoutRounding.RoundPhysical(canvas.Scale), 1, Math.Max(1, (snapped.Bottom - snapped.Top) / 4));
        int bottom = snapped.Bottom - thickness;
        if (bottom - thickness < snapped.Top)
        {
            canvas.FillPhysicalRectangle(new(snapped.Left, snapped.Top, snapped.Right - snapped.Left, 1), ink);
            return;
        }
        int upper = Math.Max(snapped.Top, bottom - 2 * thickness);
        if (kind == UnderlineKind.Double)
        {
            canvas.FillPhysicalRectangle(new(snapped.Left, bottom, snapped.Right - snapped.Left, thickness), ink);
            if (upper + thickness <= bottom)
            {
                canvas.FillPhysicalRectangle(new(snapped.Left, upper, snapped.Right - snapped.Left, thickness), ink);
            }
            return;
        }

        int on = kind == UnderlineKind.Dashed ? 3 * thickness : thickness;
        int period = kind == UnderlineKind.Curly ? 4 * thickness : on + 2 * thickness;
        for (int x = snapped.Left; x < snapped.Right; x++)
        {
            // Anchor the pattern to the grid, even when the cell is clipped or its neighbors use another ink.
            int phase = (int)((x - canvas.PhysicalOrigin.X) % period);
            if (kind != UnderlineKind.Curly && phase >= on) { continue; }
            int y = kind == UnderlineKind.Curly ? bottom - Math.Min(phase, period - phase) / 2 : bottom;
            canvas.FillPhysicalRectangle(new(x, Math.Max(upper, y), 1, thickness), ink);
        }
    }
}
