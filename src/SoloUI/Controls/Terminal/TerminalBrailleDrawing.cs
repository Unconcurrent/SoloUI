using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

internal sealed class TerminalBrailleDrawing
{
    // Unicode numbers dots 1–3 on the left, 4–6 on the right, then 7 and 8 on the bottom.
    private static ReadOnlySpan<byte> DotBits => [1, 8, 2, 16, 4, 32, 64, 128];
    private const int _maxCachedDiameter = 64;
    private const int _phases = 8;
    private readonly byte[]?[] _dotMasks = new byte[_phases * _phases][];
    private int _diameter;

    internal static bool Supports(string text) => text.Length == 1 && text[0] is >= '\u2800' and <= '\u28ff';

    internal static double Pitch(float width, float height, float scale) =>
        Math.Min((double)width * scale / 2, (double)height * scale / 4);

    internal static bool DotsTranslate(float width, float height, float source, float destination, float scale, long origin, int move)
    {
        double pitchY = (double)height * scale / 4;
        double pitch = Pitch(width, height, scale);
        if (pitch < 1) { return true; }
        int diameter = Math.Max(1, LayoutRounding.RoundPhysical(pitch * .6));
        for (int row = 0; row < 4; row++)
        {
            double offset = DotOffset(row, pitchY, diameter);
            if (diameter > _maxCachedDiameter)
            {
                // The large-dot vector path projects the logical bounds before rasterization.
                float logical = (float)(offset / scale);
                double before = LayoutRounding.AddPhysical((double)(source + logical) * scale, origin);
                double after = LayoutRounding.AddPhysical((double)(destination + logical) * scale, origin);
                if (before + move != after) { return false; }
                continue;
            }
            var (beforePixel, beforePhase) = Locate(LayoutRounding.AddPhysical((double)source * scale, origin) + offset);
            var (afterPixel, afterPhase) = Locate(LayoutRounding.AddPhysical((double)destination * scale, origin) + offset);
            if (beforePixel + move != afterPixel || beforePhase != afterPhase) { return false; }
        }
        return true;
    }

    internal bool Paint(Canvas canvas, string text, RectangleF box, Color color)
    {
        if (!Supports(text)) { return false; }
        int pattern = text[0] - '⠀';
        if (pattern == 0) { return true; }

        double pitchX = (double)box.Width * canvas.Scale / 2;
        double pitchY = (double)box.Height * canvas.Scale / 4;
        double pitch = Math.Min(pitchX, pitchY);
        if (pitch < 1) { return false; }
        int diameter = Math.Max(1, LayoutRounding.RoundPhysical(pitch * .6));
        var origin = canvas.PhysicalOrigin;
        double left = origin.AddX((double)box.Left * canvas.Scale);
        double top = origin.AddY((double)box.Top * canvas.Scale);
        uint ink = PixelOperations.Premultiply(color);
        var clip = diameter <= _maxCachedDiameter ? canvas.RasterBounds : Rectangle.Empty;
        if (diameter <= _maxCachedDiameter && diameter != _diameter)
        {
            Array.Clear(_dotMasks);
            _diameter = diameter;
        }

        for (int index = 0; index < DotBits.Length; index++)
        {
            if ((pattern & DotBits[index]) == 0) { continue; }
            double offsetX = DotOffset(index % 2, pitchX, diameter);
            double offsetY = DotOffset(index / 2, pitchY, diameter);
            if (diameter <= _maxCachedDiameter)
            {
                // Preserve the fractional position of each dot across character row and column boundaries.
                var (x, phaseX) = Locate(left + offsetX);
                var (y, phaseY) = Locate(top + offsetY);
                int size = diameter + 1;
                var visible = Rectangle.Intersect(new Rectangle(x, y, size, size), clip);
                if (visible.Width <= 0 || visible.Height <= 0) { continue; }
                int offset = ((visible.Y - y) * size) + visible.X - x;
                var mask = _dotMasks[(phaseY * _phases) + phaseX] ??= CreateMask(diameter, phaseX, phaseY);
                canvas.BlendGlyphMask(visible, mask.AsSpan(offset), size, ink, transfer: null);
            }
            else
            {
                float size = diameter / canvas.Scale;
                canvas.FillEllipse(new RectangleF(box.Left + (float)(offsetX / canvas.Scale),
                    box.Top + (float)(offsetY / canvas.Scale), size, size), color);
            }
        }
        return true;
    }

    private static double DotOffset(int index, double pitch, int diameter) => ((index + .5) * pitch) - (diameter / 2d);

    private static (int Position, int Phase) Locate(double coordinate)
    {
        double start = Math.Floor(coordinate);
        int phase = LayoutRounding.RoundPhysical((coordinate - start) * _phases);
        return phase == _phases
            ? (LayoutRounding.RoundPhysical(start + 1), 0)
            : (LayoutRounding.RoundPhysical(start), phase);
    }

    private static byte[] CreateMask(int diameter, int phaseX, int phaseY)
    {
        // A displaced dot can extend into one more pixel. Integrate horizontal disk coverage on eight sample rows per pixel.
        const int samples = 8;
        int size = diameter + 1;
        var mask = new byte[size * size];
        double radius = diameter / 2d;
        double centerX = radius + ((double)phaseX / _phases);
        double centerY = radius + ((double)phaseY / _phases);
        Span<double> coverage = stackalloc double[size];
        for (int y = 0; y < size; y++)
        {
            coverage.Clear();
            for (int sample = 0; sample < samples; sample++)
            {
                double dy = y + ((sample + .5) / samples) - centerY;
                double reachSquared = (radius * radius) - (dy * dy);
                if (reachSquared <= 0) { continue; }
                double reach = Math.Sqrt(reachSquared);
                double left = centerX - reach;
                double right = centerX + reach;
                for (int x = (int)Math.Floor(left); x < (int)Math.Ceiling(right); x++)
                {
                    coverage[x] += Math.Min(x + 1, right) - Math.Max(x, left);
                }
            }
            for (int x = 0; x < size; x++)
            {
                mask[(y * size) + x] = (byte)LayoutRounding.RoundPhysical(coverage[x] * 255 / samples);
            }
        }
        return mask;
    }
}
