using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Input;

internal static class CursorHands
{
    internal static Cursor Open { get; } = Create(
    [
        "                        ",
        "           ##           ",
        "           #.#          ",
        "       ## #..# ##       ",
        "      #..##..##..#      ",
        "      #..##..##..# ##   ",
        "      #..##..##..##..#  ",
        "       #..#..#..# #..#  ",
        "       #..#..#..##...#  ",
        "       #..#..#..##...#  ",
        "       #..#.....#...#   ",
        "  ###  #............#   ",
        " #...# #............#   ",
        " #....##............#   ",
        "  #....#............#   ",
        "   #................#   ",
        "    #...............#   ",
        "     #.............#    ",
        "      #............#    ",
        "       #..........#     ",
        "       #.........#      ",
        "       #.........#      ",
        "       ###########      ",
        "                        ",
    ], new PointF(11, 13));

    internal static Cursor Closed { get; } = Create(
    [
        "       ## ##       ",
        "    ###.##.###     ",
        "   #..........##   ",
        "   #............#  ",
        "  ##............#  ",
        " #..#...........#  ",
        " #...#..........#  ",
        "  #.............#  ",
        "   #............#  ",
        "   #...........#   ",
        "    #.........#    ",
        "     #.......#     ",
        "      #......#     ",
        "      ########     ",
    ]);

    private static Cursor Create(string[] rows, PointF? hotSpot = null)
    {
        int width = rows[0].Length;
        using var image = new Bitmap(width, rows.Length);
        var pixels = image.WritablePixels;
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < width; x++)
            {
                char sample = rows[y][x];
                if (sample == ' ') { continue; }
                int offset = y * image.Stride + x * 4;
                byte color = sample == '.' ? byte.MaxValue : (byte)0;
                pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = color;
                pixels[offset + 3] = byte.MaxValue;
            }
        }
        return Cursor.FromBitmap(image, new SizeF(width, rows.Length), hotSpot ?? new PointF(9, 7));
    }
}
