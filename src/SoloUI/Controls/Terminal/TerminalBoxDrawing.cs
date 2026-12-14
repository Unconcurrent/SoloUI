using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

internal sealed class TerminalBoxDrawing
{
    private enum Arm : byte { None, Light, Heavy, Double }

    // Two bits per arm in left, right, up, down order, indexed by the Unicode box drawing block.
    private static ReadOnlySpan<byte> Strokes =>
    [
        0x05, 0x0a, 0x50, 0xa0, 0x05, 0x0a, 0x50, 0xa0, // U+2500
        0x05, 0x0a, 0x50, 0xa0, 0x44, 0x48, 0x84, 0x88, // U+2508
        0x41, 0x42, 0x81, 0x82, 0x14, 0x18, 0x24, 0x28, // U+2510
        0x11, 0x12, 0x21, 0x22, 0x54, 0x58, 0x64, 0x94, // U+2518
        0xa4, 0x68, 0x98, 0xa8, 0x51, 0x52, 0x61, 0x91, // U+2520
        0xa1, 0x62, 0x92, 0xa2, 0x45, 0x46, 0x49, 0x4a, // U+2528
        0x85, 0x86, 0x89, 0x8a, 0x15, 0x16, 0x19, 0x1a, // U+2530
        0x25, 0x26, 0x29, 0x2a, 0x55, 0x56, 0x59, 0x5a, // U+2538
        0x65, 0x95, 0xa5, 0x66, 0x69, 0x96, 0x99, 0x6a, // U+2540
        0x9a, 0xa6, 0xa9, 0xaa, 0x05, 0x0a, 0x50, 0xa0, // U+2548
        0x0f, 0xf0, 0x4c, 0xc4, 0xcc, 0x43, 0xc1, 0xc3, // U+2550
        0x1c, 0x34, 0x3c, 0x13, 0x31, 0x33, 0x5c, 0xf4, // U+2558
        0xfc, 0x53, 0xf1, 0xf3, 0x4f, 0xc5, 0xcf, 0x1f, // U+2560
        0x35, 0x3f, 0x5f, 0xf5, 0xff, 0x44, 0x41, 0x11, // U+2568
        0x14, 0x00, 0x00, 0x00, 0x01, 0x10, 0x04, 0x40, // U+2570
        0x02, 0x20, 0x08, 0x80, 0x09, 0x90, 0x06, 0x60, // U+2578
    ];

    private readonly DrawingPath _path = new();

    internal static bool Supports(string? text) => text is { Length: 1 } && text[0] is >= '─' and <= '╿';

    internal bool Paint(Canvas canvas, string text, int column, float cellWidth, float cellHeight,
        float top, float bottom, Color color)
    {
        if (!Supports(text)) { return false; }
        float scale = canvas.Scale;
        var box = TerminalCellRaster.Bounds(column, cellWidth, top, bottom, canvas.PhysicalOrigin, scale);
        if (box.Width <= 0 || box.Height <= 0) { return true; }

        int centerX = box.Left + (box.Width / 2);
        int centerY = box.Top + (box.Height / 2);
        int maximum = Math.Max(1, Math.Min(box.Width, box.Height) / 3);
        int unit = Math.Clamp(LayoutRounding.RoundPhysical((double)cellHeight * scale * (0.12 / 1.35)), 1, maximum);
        var symbol = text[0];
        int stroke = Strokes[symbol - '─'];
        var left = (Arm)(stroke & 3);
        var right = (Arm)((stroke >> 2) & 3);
        var up = (Arm)((stroke >> 4) & 3);
        var down = (Arm)(stroke >> 6);
        if (symbol is >= '╭' and <= '╳')
        {
            PaintPath(canvas, symbol, box, centerX, centerY, unit, right != Arm.None, down != Arm.None, color);
            return true;
        }

        int dashes = symbol switch
        {
            >= '┄' and <= '┇' => 3,
            >= '┈' and <= '┋' => 4,
            >= '╌' and <= '╏' => 2,
            _ => 0,
        };
        if (dashes != 0)
        {
            bool horizontal = left != Arm.None;
            var band = Band(horizontal ? centerY : centerX, horizontal ? left : up, unit);
            PaintDashes(canvas, box, band, horizontal, dashes, color);
            return true;
        }

        Span<Rectangle> pieces = stackalloc Rectangle[8];
        int count = 0;
        if (left == right && up == Arm.None && down == Arm.None)
        {
            AddHorizontal(pieces, ref count, box.Left, box.Right, centerY, left, unit);
        }
        else if (up == down && left == Arm.None && right == Arm.None)
        {
            AddVertical(pieces, ref count, box.Top, box.Bottom, centerX, up, unit);
        }
        else if ((left == Arm.Double && right == Arm.None || right == Arm.Double && left == Arm.None) &&
                 (up == Arm.Double && down == Arm.None || down == Arm.Double && up == Arm.None))
        {
            AddDoubleCorner(pieces, ref count, box, centerX, centerY, unit, right == Arm.Double, down == Arm.Double);
        }
        else
        {
            var horizontal = Band(centerY, (Arm)Math.Max((int)left, (int)right), unit);
            var vertical = Band(centerX, (Arm)Math.Max((int)up, (int)down), unit);
            AddHorizontal(pieces, ref count, box.Left, vertical.Far, centerY, left, unit);
            AddHorizontal(pieces, ref count, vertical.Near, box.Right, centerY, right, unit);
            AddVertical(pieces, ref count, box.Top, horizontal.Far, centerX, up, unit);
            AddVertical(pieces, ref count, horizontal.Near, box.Bottom, centerX, down, unit);
        }
        PaintUnion(canvas, box, pieces[..count], color);
        return true;
    }

    private static (int Near, int Far) Band(int center, Arm arm, int unit)
    {
        int width = (int)arm * unit;
        int near = center - (width / 2);
        return (near, near + width);
    }

    private static void AddHorizontal(Span<Rectangle> pieces, ref int count, int left, int right, int center, Arm arm, int unit)
    {
        if (arm == Arm.None) { return; }
        var (near, far) = Band(center, arm, unit);
        pieces[count++] = Rectangle.FromLTRB(left, near, right, arm == Arm.Double ? near + unit : far);
        if (arm == Arm.Double) { pieces[count++] = Rectangle.FromLTRB(left, far - unit, right, far); }
    }

    private static void AddVertical(Span<Rectangle> pieces, ref int count, int top, int bottom, int center, Arm arm, int unit)
    {
        if (arm == Arm.None) { return; }
        var (near, far) = Band(center, arm, unit);
        pieces[count++] = Rectangle.FromLTRB(near, top, arm == Arm.Double ? near + unit : far, bottom);
        if (arm == Arm.Double) { pieces[count++] = Rectangle.FromLTRB(far - unit, top, far, bottom); }
    }

    private static void AddDoubleCorner(Span<Rectangle> pieces, ref int count, Rectangle box,
        int centerX, int centerY, int unit, bool towardRight, bool towardBottom)
    {
        var x = Band(centerX, Arm.Double, unit);
        var y = Band(centerY, Arm.Double, unit);
        for (int lane = 0; lane < 2; lane++)
        {
            int nearY = lane == 0 ? y.Near : y.Far - unit;
            bool nearX = (lane == 0) == (towardRight == towardBottom);
            int xStart = nearX ? x.Near : x.Far - unit;
            pieces[count++] = Rectangle.FromLTRB(towardRight ? xStart : box.Left, nearY,
                towardRight ? box.Right : xStart + unit, nearY + unit);
            pieces[count++] = Rectangle.FromLTRB(xStart, towardBottom ? nearY : box.Top,
                xStart + unit, towardBottom ? box.Bottom : nearY + unit);
        }
    }

    private static void PaintDashes(Canvas canvas, Rectangle box, (int Near, int Far) band,
        bool horizontal, int count, Color color)
    {
        int length = horizontal ? box.Width : box.Height;
        int start = horizontal ? box.Left : box.Top;
        for (int dash = 0; dash < count; dash++)
        {
            int first = start + (((4 * dash + 1) * length) / (4 * count));
            int last = start + (((4 * dash + 3) * length) / (4 * count));
            if (last <= first) { continue; }
            var rectangle = horizontal ? Rectangle.FromLTRB(first, band.Near, last, band.Far) :
                Rectangle.FromLTRB(band.Near, first, band.Far, last);
            canvas.FillPhysicalRectangle(Rectangle.Intersect(rectangle, box), color);
        }
    }

    private void PaintPath(Canvas canvas, char symbol, Rectangle box, int centerX, int centerY,
        int unit, bool towardRight, bool towardBottom, Color color)
    {
        // The cell has already been snapped. Keep its stroke local so moving to another row only translates the raster.
        PointF Point(double x, double y) => new((float)(x - box.Left), (float)(y - box.Top));
        var topLeft = Point(box.Left, box.Top);
        var bottomRight = Point(box.Right, box.Bottom);
        using var clip = canvas.ClipPhysical(box);
        _path.Clear();
        if (symbol is >= '╱' and <= '╳')
        {
            if (symbol != '╲')
            {
                _path.MoveTo(Point(box.Right, box.Top));
                _path.LineTo(Point(box.Left, box.Bottom));
            }
            if (symbol != '╱')
            {
                _path.MoveTo(topLeft);
                _path.LineTo(bottomRight);
            }
        }
        else
        {
            double x = Band(centerX, Arm.Light, unit).Near + (unit / 2d);
            double y = Band(centerY, Arm.Light, unit).Near + (unit / 2d);
            int edgeX = towardRight ? box.Right : box.Left;
            int edgeY = towardBottom ? box.Bottom : box.Top;
            double dx = (edgeX - x) * 0.75;
            double dy = (edgeY - y) * 0.75;
            const double tangent = 1 - 0.5522847498307936;
            _path.MoveTo(Point(edgeX, y));
            _path.LineTo(Point(x + dx, y));
            _path.CubicTo(Point(x + (dx * tangent), y), Point(x, y + (dy * tangent)), Point(x, y + dy));
            _path.LineTo(Point(x, edgeY));
        }
        canvas.DrawPhysicalPath(_path, new(box.Left, box.Top), unit, color);
    }

    private static void PaintUnion(Canvas canvas, Rectangle box, Span<Rectangle> pieces, Color color)
    {
        if (pieces.Length == 1)
        {
            canvas.FillPhysicalRectangle(Rectangle.Intersect(pieces[0], box), color);
            return;
        }

        // At a join, paint overlapping stems once so translucent foregrounds keep their opacity.
        Span<int> limits = stackalloc int[16];
        for (int index = 0; index < pieces.Length; index++)
        {
            var piece = Rectangle.Intersect(box, pieces[index]);
            pieces[index] = piece;
            limits[index * 2] = piece.Top;
            limits[index * 2 + 1] = piece.Bottom;
        }
        limits = limits[..(pieces.Length * 2)];
        limits.Sort();
        pieces.Sort(static (left, right) => left.Left.CompareTo(right.Left));
        for (int index = 1; index < limits.Length; index++)
        {
            int top = limits[index - 1];
            int bottom = limits[index];
            if (top == bottom) { continue; }
            int left = int.MinValue;
            int right = int.MinValue;
            foreach (var piece in pieces)
            {
                if (piece.Top > top || piece.Bottom < bottom || piece.Width <= 0) { continue; }
                if (piece.Left > right)
                {
                    if (left < right) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(left, top, right, bottom), color); }
                    left = piece.Left;
                }
                right = Math.Max(right, piece.Right);
            }
            if (left < right) { canvas.FillPhysicalRectangle(Rectangle.FromLTRB(left, top, right, bottom), color); }
        }
    }
}
