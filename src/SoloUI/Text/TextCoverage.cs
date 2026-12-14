using System.Drawing;

namespace SoloUI.Text;

internal static class TextCoverage
{
    internal const double Gamma = 1.8;
    internal const double Contrast = 0.05;
    private const int _levels = 128;
    private const int _planeLength = _levels * 256;
    private static readonly Plane?[] _transfers = new Plane[_levels];
    private static readonly Lock _initialization = new();

    internal static Plane ForColor(Color foreground)
    {
        int luminance = ((foreground.R * 54) + (foreground.G * 183) + (foreground.B * 19) + 128) >> 8;
        int level = luminance >> 1;
        return Volatile.Read(ref _transfers[level]) ?? InitializePlane(level);
    }

    private static Plane InitializePlane(int foreground)
    {
        lock (_initialization)
        {
            if (_transfers[foreground] is { } ready) { return ready; }
            Plane plane = new(foreground);
            Volatile.Write(ref _transfers[foreground], plane);
            return plane;
        }
    }

    internal sealed class Plane
    {
        private readonly int _foreground;
        private readonly double _foregroundEncoded;
        private readonly double _foregroundLinear;
        private readonly byte[] _values = new byte[_planeLength];
        private long _lowerRows;
        private long _upperRows;

        internal Plane(int foreground)
        {
            _foreground = foreground;
            _foregroundEncoded = Encode(foreground);
            _foregroundLinear = Math.Pow(_foregroundEncoded, Gamma);
        }

        internal ReadOnlySpan<byte> Row(int background)
        {
            // Publish completed rows independently. Once visible, a row is immutable.
            ref long ready = ref (background < 64 ? ref _lowerRows : ref _upperRows);
            long bit = 1L << (background & 63);
            var row = _values.AsSpan(background * 256, 256);
            if ((Volatile.Read(ref ready) & bit) == 0) { InitializeRow(background, row, bit, ref ready); }
            return row;
        }

        private void InitializeRow(int background, Span<byte> row, long bit, ref long ready)
        {
            lock (_initialization)
            {
                if ((ready & bit) != 0) { return; }
                double backgroundEncoded = Encode(background);
                double backgroundLinear = Math.Pow(backgroundEncoded, Gamma);
                for (int coverage = 1; coverage < 255; coverage++)
                {
                    double amount = (double)coverage / 255;
                    amount += Contrast * amount * (1 - amount);
                    double corrected = _foreground == background ? amount
                        : (Math.Pow(backgroundLinear + (amount * (_foregroundLinear - backgroundLinear)), 1 / Gamma) - backgroundEncoded)
                            / (_foregroundEncoded - backgroundEncoded);
                    row[coverage] = (byte)Math.Floor((Math.Clamp(corrected, 0, 1) * 255) + 0.5);
                }

                row[255] = 255;
                Volatile.Write(ref ready, ready | bit);
            }
        }
    }

    private static double Encode(int level) =>
        (level switch { 0 => 0, _levels - 1 => 255, _ => (level * 2) + 0.5 }) / 255;
}
