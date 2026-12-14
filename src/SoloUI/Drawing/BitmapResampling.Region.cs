namespace SoloUI.Drawing;

internal static partial class BitmapResampling
{
    internal static void SampleRow(ReadOnlySpan<byte> source, int width, int height, ImageRegion region,
        double left, double top, double targetWidth, double targetHeight, int x, int y, Span<byte> row, ImageSampling sampling)
    {
        bool areaX = UseArea(region.Width, targetWidth, sampling);
        bool areaY = UseArea(region.Height, targetHeight, sampling);
        AxisSample vertical = AxisSample.Create(y - top, region.Y, region.Height, height, targetHeight, sampling, areaY);
        for (int index = 0; index < row.Length / 4; index++)
        {
            AxisSample horizontal = AxisSample.Create(x + index - left, region.X, region.Width, width,
                targetWidth, sampling, areaX);
            Sample(source, width, horizontal, vertical, row.Slice(index * 4, 4));
        }
    }

    private static void Sample(ReadOnlySpan<byte> source, int width, AxisSample horizontal, AxisSample vertical, Span<byte> output)
    {
        PixelSum sum = default;
        for (int sy = vertical.First; sy <= vertical.Last; sy++)
        {
            double weightY = vertical.Weight(sy);
            for (int sx = horizontal.First; sx <= horizontal.Last; sx++)
            {
                double weight = weightY * horizontal.Weight(sx);
                int offset = ((sy * width) + sx) * 4;
                sum.Blue += source[offset] * weight;
                sum.Green += source[offset + 1] * weight;
                sum.Red += source[offset + 2] * weight;
                sum.Alpha += source[offset + 3] * weight;
            }
        }

        byte alpha = Round(sum.Alpha);
        output[0] = Math.Min(Round(sum.Blue), alpha);
        output[1] = Math.Min(Round(sum.Green), alpha);
        output[2] = Math.Min(Round(sum.Red), alpha);
        output[3] = alpha;
    }
}

internal readonly record struct ImageRegion(double X, double Y, double Width, double Height);
