using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

internal static class TerminalCellRaster
{
    internal static Rectangle Bounds(int column, float cellWidth, float top, float bottom, PhysicalPoint origin, float scale,
        int columns = 1) => Rectangle.FromLTRB(
        LayoutRounding.RoundPhysical(origin.AddX((double)(column * cellWidth) * scale)),
        LayoutRounding.RoundPhysical(origin.AddY((double)top * scale)),
        LayoutRounding.RoundPhysical(origin.AddX((double)((column + columns) * cellWidth) * scale)),
        LayoutRounding.RoundPhysical(origin.AddY((double)bottom * scale)));

    internal static bool IsShade(string? text) => text is { Length: 1 } && text[0] is >= '\u2591' and <= '\u2593';

    internal static bool IsFill(string? text) => text is { Length: 1 } && text[0] is '■' or >= '▀' and <= '▟';

    internal static bool PaintFill(Canvas canvas, string text, int column, float cellWidth, float top, float bottom, Color ink)
    {
        if (!IsFill(text)) { return false; }
        var cell = Bounds(column, cellWidth, top, bottom, canvas.PhysicalOrigin, canvas.Scale);
        if (cell.Width <= 0 || cell.Height <= 0) { return true; }
        char symbol = text[0];
        if (IsShade(text))
        {
            PaintShade(canvas, cell, symbol - '░' + 1, ink);
            return true;
        }
        if (symbol is >= '▖' and <= '▟')
        {
            PaintQuadrants(canvas, cell, symbol, ink);
            return true;
        }

        int left = cell.Left, right = cell.Right, upper = cell.Top, lower = cell.Bottom;
        switch (symbol)
        {
            case '■':
                // The square is a centered band. Base its height on the nominal pitch, independent of the column's rounding.
                int height = Math.Clamp(LayoutRounding.RoundPhysical((double)cellWidth * canvas.Scale), 1, cell.Height);
                upper += (cell.Height - height) / 2;
                lower = upper + height;
                break;
            case '▀': lower = Edge(cell.Top, cell.Height, 4); break;
            case >= '▁' and <= '▇': upper = Edge(cell.Top, cell.Height, '█' - symbol); break;
            case >= '▉' and <= '▏': right = Edge(cell.Left, cell.Width, '▐' - symbol); break;
            case '▐': left = Edge(cell.Left, cell.Width, 4); break;
            case '▔': lower = Edge(cell.Top, cell.Height, 1); break;
            case '▕': left = Edge(cell.Left, cell.Width, 7); break;
        }
        canvas.FillPhysicalRectangle(Rectangle.FromLTRB(left, upper, right, lower), ink);
        return true;
    }

    private static int Edge(int start, int length, int eighths) => start + (length * eighths + 4) / 8;

    private static void PaintQuadrants(Canvas canvas, in Rectangle cell, char symbol, Color ink)
    {
        // Bits run from upper left to lower right in reading order.
        ReadOnlySpan<byte> quadrants = [4, 8, 1, 13, 9, 7, 11, 2, 6, 14];
        int mask = quadrants[symbol - '▖'];
        int horizontal = Edge(cell.Left, cell.Width, 4);
        int vertical = Edge(cell.Top, cell.Height, 4);
        if ((mask & 1) != 0) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(cell.Left, cell.Top, horizontal, vertical), ink); }
        if ((mask & 2) != 0) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(horizontal, cell.Top, cell.Right, vertical), ink); }
        if ((mask & 4) != 0) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(cell.Left, vertical, horizontal, cell.Bottom), ink); }
        if ((mask & 8) != 0) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(horizontal, vertical, cell.Right, cell.Bottom), ink); }
    }

    private static void PaintShade(Canvas canvas, in Rectangle cell, int level, Color ink)
    {
        // Use one screen-local pattern over every shaded cell so the pattern does not restart at rounded edges.
        ReadOnlySpan<byte> bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
        var visible = Rectangle.Intersect(cell, canvas.RasterBounds);
        for (int y = visible.Top; y < visible.Bottom; y++)
        {
            int row = ((int)(y - canvas.PhysicalOrigin.Y) & 3) * 4;
            for (int x = visible.Left; x < visible.Right; x++)
            {
                int index = row + ((int)(x - canvas.PhysicalOrigin.X) & 3);
                if (bayer[index] < level * 4) { canvas.FillPhysicalRectangle(new(x, y, 1, 1), ink); }
            }
        }
    }
}
