namespace SoloUI.Text;

internal sealed class GlyphMask
{
    private byte[] _pixels = [];

    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal int Left { get; private set; }
    internal int Top { get; private set; }
    internal bool RequiresVector { get; private set; }
    internal ReadOnlySpan<byte> Pixels => WritablePixels;
    internal Span<byte> WritablePixels => _pixels.AsSpan(0, Width * Height);
    internal long CapacityBytes => 64 + _pixels.LongLength;

    internal void Prepare(int width, int height, int left, int top)
    {
        RequiresVector = false;
        long length = (long)width * height;
        if (length > Array.MaxLength) { throw new ArgumentOutOfRangeException(nameof(width), "The glyph mask is too large."); }
        if (_pixels.Length < length)
        {
            long growth = Math.Max(length, Math.Max(16, (long)_pixels.Length * 2));
            Array.Resize(ref _pixels, (int)Math.Min(Array.MaxLength, growth));
        }

        Width = width;
        Height = height;
        Left = left;
        Top = top;
    }

    internal void PrepareVector()
    {
        Prepare(0, 0, 0, 0);
        RequiresVector = true;
    }
}
