using System.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Input;

// Portable artwork for named shapes that the active native provider cannot supply.
internal static class CursorArtwork
{
    private const int _size = 24;
    private const int _center = 12;
    private static readonly Cursor?[] _images = CreateImages();

    internal static Cursor Get(SystemCursor kind) =>
        _images[(int)kind] ?? throw new ArgumentOutOfRangeException(nameof(kind));

    private static Cursor?[] CreateImages()
    {
        var kinds = Enum.GetValues<SystemCursor>();
        var images = new Cursor?[kinds.Length];
        foreach (var kind in kinds)
        {
            if (kind != SystemCursor.Custom) { images[(int)kind] = Create(kind); }
        }
        return images;
    }

    private static Cursor Create(SystemCursor kind)
    {
        if (kind == SystemCursor.Grab) { return CursorHands.Open; }
        if (kind == SystemCursor.Grabbing) { return CursorHands.Closed; }

        var glyph = new Glyph();
        var hotSpot = new PointF(_center, _center);
        switch (kind)
        {
            case SystemCursor.Arrow:
            case SystemCursor.Alias:
            case SystemCursor.Copy:
            case SystemCursor.Help:
            case SystemCursor.NoDrop:
            case SystemCursor.Progress:
                hotSpot = new(2, 2);
                glyph.Pointer();
                glyph.Badge(kind);
                break;
            case SystemCursor.IBeam:
            case SystemCursor.VerticalText:
                glyph.Text(kind == SystemCursor.VerticalText);
                break;
            case SystemCursor.Hand:
                hotSpot = new(9, 2);
                glyph.Line(9, 2, 9, 14);
                glyph.Line(9, 2, 12, 2);
                glyph.Line(12, 2, 12, 10);
                glyph.Line(12, 10, 18, 12);
                glyph.Line(18, 12, 16, 21);
                glyph.Line(16, 21, 10, 21);
                glyph.Line(10, 21, 5, 13);
                glyph.Line(5, 13, 7, 11);
                glyph.Line(7, 11, 9, 14);
                break;
            case SystemCursor.Crosshair:
            case SystemCursor.Cell:
                glyph.Line(4, 12, 20, 12);
                glyph.Line(12, 4, 12, 20);
                if (kind == SystemCursor.Cell) { glyph.Box(8, 8, 16, 16); }
                break;
            case SystemCursor.Wait:
                glyph.Ring(12, 12, 8);
                glyph.Line(12, 12, 12, 7);
                glyph.Line(12, 12, 16, 15);
                break;
            case SystemCursor.NotAllowed:
                glyph.Ring(12, 12, 8);
                glyph.Line(6, 18, 18, 6);
                break;
            case SystemCursor.ZoomIn:
            case SystemCursor.ZoomOut:
                hotSpot = new(10, 10);
                glyph.Ring(10, 10, 6);
                glyph.Line(15, 15, 21, 21);
                glyph.Line(16, 15, 21, 20);
                glyph.Line(7, 10, 13, 10);
                if (kind == SystemCursor.ZoomIn) { glyph.Line(10, 7, 10, 13); }
                break;
            case SystemCursor.Move:
                glyph.Resize(1, 0, bothEnds: true);
                glyph.Resize(0, 1, bothEnds: true);
                break;
            default:
                DrawResize(glyph, kind);
                break;
        }
        return glyph.Create(hotSpot);
    }

    private static void DrawResize(Glyph glyph, SystemCursor kind)
    {
        (int x, int y, bool bothEnds) = kind switch
        {
            SystemCursor.ResizeEast => (1, 0, false),
            SystemCursor.ResizeNorth => (0, -1, false),
            SystemCursor.ResizeNorthEast => (1, -1, false),
            SystemCursor.ResizeNorthWest => (-1, -1, false),
            SystemCursor.ResizeSouth => (0, 1, false),
            SystemCursor.ResizeSouthEast => (1, 1, false),
            SystemCursor.ResizeSouthWest => (-1, 1, false),
            SystemCursor.ResizeWest => (-1, 0, false),
            SystemCursor.ResizeHorizontal => (1, 0, true),
            SystemCursor.ResizeVertical => (0, 1, true),
            SystemCursor.ResizeTopLeftBottomRight => (1, 1, true),
            SystemCursor.ResizeTopRightBottomLeft => (-1, 1, true),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        glyph.Resize(x, y, bothEnds);
    }

    private sealed class Glyph
    {
        private readonly bool[] _ink = new bool[_size * _size];

        internal void Pointer()
        {
            Line(2, 2, 2, 16);
            Line(2, 2, 12, 12);
            Line(12, 12, 8, 12);
            Line(8, 12, 11, 18);
            Line(11, 18, 8, 20);
            Line(8, 20, 5, 14);
            Line(5, 14, 2, 16);
        }

        internal void Badge(SystemCursor kind)
        {
            switch (kind)
            {
                case SystemCursor.Alias:
                    Line(13, 20, 13, 16);
                    Line(13, 16, 21, 16);
                    Line(18, 13, 21, 16);
                    Line(21, 16, 18, 19);
                    break;
                case SystemCursor.Copy:
                    Box(13, 13, 21, 21);
                    Line(15, 17, 19, 17);
                    Line(17, 15, 17, 19);
                    break;
                case SystemCursor.Help:
                    Line(14, 13, 16, 11);
                    Line(16, 11, 19, 11);
                    Line(19, 11, 21, 13);
                    Line(21, 13, 18, 16);
                    Line(18, 16, 18, 17);
                    Set(18, 20);
                    break;
                case SystemCursor.NoDrop:
                    Ring(17, 17, 4);
                    Line(14, 20, 20, 14);
                    break;
                case SystemCursor.Progress:
                    Ring(17, 17, 4);
                    Line(17, 17, 17, 14);
                    Line(17, 17, 19, 19);
                    break;
            }
        }

        internal void Text(bool vertical)
        {
            if (vertical)
            {
                Line(5, 12, 19, 12);
                Line(5, 8, 5, 16);
                Line(19, 8, 19, 16);
            }
            else
            {
                Line(12, 5, 12, 19);
                Line(8, 5, 16, 5);
                Line(8, 19, 16, 19);
            }
        }

        internal void Resize(int x, int y, bool bothEnds)
        {
            Line(_center - x * 8, _center - y * 8, _center + x * 8, _center + y * 8);
            Head(x, y);
            if (bothEnds) { Head(-x, -y); }
        }

        private void Head(int x, int y)
        {
            int tipX = _center + x * 8, tipY = _center + y * 8;
            int baseX = _center + x * 3, baseY = _center + y * 3;
            Line(tipX, tipY, baseX - y * 3, baseY + x * 3);
            Line(tipX, tipY, baseX + y * 3, baseY - x * 3);
        }

        internal void Box(int left, int top, int right, int bottom)
        {
            Line(left, top, right, top);
            Line(right, top, right, bottom);
            Line(right, bottom, left, bottom);
            Line(left, bottom, left, top);
        }

        internal void Ring(int x, int y, int radius)
        {
            int min = radius * (radius - 1);
            int max = radius * (radius + 1);
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int distance = dx * dx + dy * dy;
                    if (distance >= min && distance <= max) { Set(x + dx, y + dy); }
                }
            }
        }

        internal void Line(int x, int y, int endX, int endY)
        {
            int dx = Math.Abs(endX - x), dy = -Math.Abs(endY - y);
            int stepX = Math.Sign(endX - x), stepY = Math.Sign(endY - y);
            int error = dx + dy;
            while (true)
            {
                Set(x, y);
                if (x == endX && y == endY) { break; }
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x += stepX; }
                if (twice <= dx) { error += dx; y += stepY; }
            }
        }

        private void Set(int x, int y) => _ink[y * _size + x] = true;

        internal Cursor Create(PointF hotSpot)
        {
            using var image = new Bitmap(_size, _size);
            var pixels = image.WritablePixels;
            for (int y = 1; y < _size - 1; y++)
            {
                for (int x = 1; x < _size - 1; x++)
                {
                    if (!_ink[y * _size + x]) { continue; }
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int index = (y + dy) * _size + x + dx;
                            var pixel = pixels.Slice(index * 4, 4);
                            if (_ink[index]) { pixel[3] = 255; }
                            else { pixel.Fill(255); }
                        }
                    }
                }
            }
            return Cursor.FromBitmap(image, new SizeF(_size, _size), hotSpot);
        }
    }
}
