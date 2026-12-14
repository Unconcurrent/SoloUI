using System.Drawing;

namespace SoloUI.Drawing;

internal sealed class RectangleShadowRasterizer
{
    private double[] _horizontal = [];
    private byte[] _coverage = [];

    internal void Draw(Canvas canvas, double left, double top, double right, double bottom, double radius, uint color)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        int x0 = (int)Math.Clamp(Math.Floor(left - radius), clip.Left, clip.Right);
        int x1 = (int)Math.Clamp(Math.Ceiling(right + radius), clip.Left, clip.Right);
        int y0 = (int)Math.Clamp(Math.Floor(top - radius), clip.Top, clip.Bottom);
        int y1 = (int)Math.Clamp(Math.Ceiling(bottom + radius), clip.Top, clip.Bottom);
        int width = x1 - x0;
        if (width <= 0 || y1 <= y0) { return; }
        if (_horizontal.Length < width)
        {
            Array.Resize(ref _horizontal, width);
            Array.Resize(ref _coverage, width);
        }

        double sigma = radius / 3;
        for (int index = 0; index < width; index++)
        {
            double center = x0 + index + 0.5;
            _horizontal[index] = Math.Max(0, Cdf((center - left) / sigma) - Cdf((center - right) / sigma));
        }

        for (int y = y0; y < y1; y++)
        {
            double vertical = Math.Max(0, Cdf(((y + 0.5) - top) / sigma) - Cdf(((y + 0.5) - bottom) / sigma));
            for (int index = 0; index < width; index++)
            {
                _coverage[index] = (byte)Math.Clamp((int)Math.Floor((_horizontal[index] * vertical * 255) + 0.5), 0, 255);
            }

            canvas.BlendCoverageRow(x0, y, _coverage.AsSpan(0, width), color);
        }
    }

    private static double Cdf(double value)
    {
        if (value <= -8) { return 0; }
        if (value >= 8) { return 1; }
        double x = Math.Abs(value);
        double t = 1 / (1 + (0.2316419 * x));
        double polynomial = t * (0.319381530 + (t * (-0.356563782
            + (t * (1.781477937 + (t * (-1.821255978 + (t * 1.330274429))))))));
        double tail = 0.3989422804014327 * Math.Exp(-x * x / 2) * polynomial;
        return value < 0 ? tail : 1 - tail;
    }
}
