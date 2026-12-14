namespace SoloUI.Drawing;

internal static partial class BitmapResampling
{
    internal static Bitmap Resize(ReadOnlySpan<byte> source, int width, int height, int targetWidth, int targetHeight,
        ImageSampling sampling = ImageSampling.Default)
    {
        _ = Bitmap.GetPixelLength(targetWidth, targetHeight);
        Validate(source, width, height, sampling);
        Bitmap result = new(targetWidth, targetHeight);
        ResizeCore(source, width, height, result.WritablePixels, targetWidth, targetHeight, sampling);
        return result;
    }

    internal static void ResizeTo(ReadOnlySpan<byte> source, int width, int height, Span<byte> destination,
        int targetWidth, int targetHeight, ImageSampling sampling = ImageSampling.Default)
    {
        int expected = Bitmap.GetPixelLength(targetWidth, targetHeight);
        if (destination.Length != expected)
        {
            throw new ArgumentException("The destination must match the target dimensions exactly.", nameof(destination));
        }

        Validate(source, width, height, sampling);
        if ((width != targetWidth || height != targetHeight) && source.Overlaps(destination))
        {
            throw new ArgumentException("Resizing requires independent source and destination storage.", nameof(destination));
        }

        ResizeCore(source, width, height, destination, targetWidth, targetHeight, sampling);
    }

    private static void Validate(ReadOnlySpan<byte> source, int width, int height, ImageSampling sampling)
    {
        _ = Bitmap.ValidateImport(width, height, source);
        if (sampling is < ImageSampling.Default or > ImageSampling.Area)
        {
            throw new ArgumentOutOfRangeException(nameof(sampling));
        }
    }

    private static void ResizeCore(ReadOnlySpan<byte> source, int width, int height, Span<byte> destination,
        int targetWidth, int targetHeight, ImageSampling sampling)
    {
        if (width == targetWidth && height == targetHeight)
        {
            source.CopyTo(destination);
            return;
        }

        bool areaX = UseArea(width, targetWidth, sampling);
        bool areaY = UseArea(height, targetHeight, sampling);
        for (int y = 0; y < targetHeight; y++)
        {
            AxisSample vertical = AxisSample.Create(y, height, targetHeight, sampling, areaY);
            for (int x = 0; x < targetWidth; x++)
            {
                AxisSample horizontal = AxisSample.Create(x, width, targetWidth, sampling, areaX);
                int output = ((y * targetWidth) + x) * 4;
                Sample(source, width, horizontal, vertical, destination.Slice(output, 4));
            }
        }
    }

    private static bool UseArea(double source, double target, ImageSampling sampling) => sampling switch
    {
        ImageSampling.Default => target * 2 < source,
        ImageSampling.Area => target < source,
        _ => false,
    };

    private static byte Round(double value) => (byte)Math.Clamp((int)Math.Floor(value + 0.5), 0, 255);

    private struct PixelSum
    {
        internal double Blue;
        internal double Green;
        internal double Red;
        internal double Alpha;
    }

    private readonly struct AxisSample(int first, int last, double from, double to, bool area)
    {
        internal int First { get; } = first;
        internal int Last { get; } = last;

        internal double Weight(int pixel)
        {
            if (First == Last) { return 1; }
            if (area) { return (Math.Min(to, pixel + 1) - Math.Max(from, pixel)) / (to - from); }
            return pixel == First ? 1 - (from - First) : from - First;
        }

        internal static AxisSample Create(int coordinate, int sourceSize, int targetSize, ImageSampling sampling, bool area)
            => Create(coordinate, 0, sourceSize, sourceSize, targetSize, sampling, area);

        internal static AxisSample Create(double coordinate, double start, double length, int sourceSize,
            double targetSize, ImageSampling sampling, bool area)
        {
            int minimum = Math.Clamp((int)Math.Floor(start), 0, sourceSize - 1);
            int maximum = Math.Clamp((int)Math.Ceiling(start + length) - 1, minimum, sourceSize - 1);
            if (sampling == ImageSampling.NearestNeighbor)
            {
                int pixel = Math.Clamp((int)Math.Floor(start + ((coordinate + 0.5) * length / targetSize)), minimum, maximum);
                return new(pixel, pixel, 0, 0, false);
            }

            if (area)
            {
                double ratio = length / targetSize;
                double from = start + (coordinate * ratio);
                double to = coordinate == targetSize - 1 ? start + length : start + ((coordinate + 1) * ratio);
                int first = Math.Clamp((int)Math.Floor(from), minimum, maximum);
                int last = Math.Clamp((int)Math.Ceiling(to) - 1, first, maximum);
                return new(first, last, from, to, true);
            }

            double center = Math.Clamp(start + (((coordinate + 0.5) * length / targetSize) - 0.5), minimum, maximum);
            int left = (int)Math.Floor(center);
            int right = center == left ? left : Math.Min(left + 1, maximum);
            return new(left, right, center, 0, false);
        }
    }
}
