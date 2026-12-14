using System.Diagnostics.CodeAnalysis;

namespace SoloUI.Drawing;

/// <summary>Owns a tightly packed image of premultiplied BGRA8 pixels in encoded sRGB.</summary>
/// <remarks>This managed type does not depend on System.Drawing.Common.</remarks>
public sealed partial class Bitmap : IDisposable
{
    private byte[]? _pixels;

    /// <summary>Creates a transparent image with the given positive physical pixel dimensions.</summary>
    public Bitmap(int width, int height)
        : this(width, height, GetPixelLength(width, height))
    {
    }

    /// <summary>Copies tightly packed premultiplied BGRA8 bytes into a new, independently owned image.</summary>
    /// <exception cref="ArgumentException">The byte count is wrong or a colour component exceeds its alpha.</exception>
    public Bitmap(int width, int height, ReadOnlySpan<byte> pixels)
        : this(width, height, ValidateImport(width, height, pixels))
    {
        pixels.CopyTo(WritablePixels);
    }

    private Bitmap(int width, int height, int pixelLength)
    {
        Width = width;
        Height = height;
        Stride = width * 4;
        _pixels = new byte[pixelLength];
    }

    /// <summary>Gets the width in physical pixels, including after disposal.</summary>
    public int Width { get; }

    /// <summary>Gets the height in physical pixels, including after disposal.</summary>
    public int Height { get; }

    /// <summary>Gets the byte distance between consecutive rows; this is four times <see cref="Width"/>.</summary>
    public int Stride { get; }

    /// <summary>Gets the image bytes in row order, with blue, green, red and alpha bytes per pixel.</summary>
    /// <remarks>The view reflects subsequent drawing. Do not retain it beyond the bitmap's lifetime.</remarks>
    /// <exception cref="ObjectDisposedException">The image is disposed.</exception>
    public ReadOnlySpan<byte> Pixels
    {
        get
        {
            var pixels = _pixels;
            ObjectDisposedException.ThrowIf(pixels is null, this);
            return pixels;
        }
    }

    /// <summary>Gets the loaded input while it can still reproduce these pixels, or null for generated or modified pixels.</summary>
    public ArtworkOrigin? Origin { get; private set; }

    internal Span<byte> WritablePixels
    {
        get
        {
            VerifyAlive();
            if (Origin is not null) { Origin = null; }
            return _pixels;
        }
    }

    [MemberNotNull(nameof(_pixels))]
    internal void VerifyAlive() => ObjectDisposedException.ThrowIf(_pixels is null, this);

    internal bool IsDisposed => _pixels is null;
    internal event Action? Disposed;

    /// <summary>Copies all pixels into the beginning of the destination, leaving any remaining bytes unchanged.</summary>
    /// <exception cref="ArgumentException">The destination is shorter than the image.</exception>
    /// <exception cref="ObjectDisposedException">The image is disposed.</exception>
    public void CopyPixelsTo(Span<byte> destination) => Pixels.CopyTo(destination);

    /// <summary>Releases the owned storage. Repeated disposal is harmless.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pixels, null) is null) { return; }
        Origin = null;
        Disposed?.Invoke();
    }

    internal static int GetPixelLength(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        long stride = (long)width * 4;
        if (stride > Array.MaxLength / height)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The image exceeds the supported storage length.");
        }

        return (int)stride * height;
    }

    internal static int ValidateImport(int width, int height, ReadOnlySpan<byte> pixels)
    {
        int length = GetPixelLength(width, height);
        if (pixels.Length != length)
        {
            throw new ArgumentException("The pixel count must exactly match the image dimensions.", nameof(pixels));
        }

        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = pixels[i + 3];
            if (pixels[i] > alpha || pixels[i + 1] > alpha || pixels[i + 2] > alpha)
            {
                throw new ArgumentException("Colour components must be premultiplied by alpha.", nameof(pixels));
            }
        }

        return length;
    }
}
