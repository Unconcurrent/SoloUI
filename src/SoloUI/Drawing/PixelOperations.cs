using SoloUI.Text;
using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

internal static partial class PixelOperations
{
    internal static byte Straight(uint premultiplied, uint alpha) =>
        alpha == 0 ? (byte)0 : (byte)Math.Min(255u, (premultiplied * 255 + alpha / 2) / alpha);

    internal static uint Premultiply(in Color color)
    {
        if (color.IsEmpty)
        {
            throw new ArgumentException("An unset colour cannot be drawn.", nameof(color));
        }

        uint alpha = color.A;
        return Multiply(color.B, alpha) | (Multiply(color.G, alpha) << 8)
            | (Multiply(color.R, alpha) << 16) | (alpha << 24);
    }

    internal static void Fill(Span<byte> destination, uint source)
    {
        uint alpha = source >> 24;
        if (alpha == 0)
        {
            return;
        }

        if (alpha == 255)
        {
            uint storage = BitConverter.IsLittleEndian ? source : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(source);
            MemoryMarshal.Cast<byte, uint>(destination).Fill(storage);
            return;
        }

        uint inverse = 255 - alpha;
        if (BitConverter.IsLittleEndian)
        {
            BlendPacked(MemoryMarshal.Cast<byte, uint>(destination), source, inverse);
            return;
        }

        for (int i = 0; i < destination.Length; i += 4)
        {
            destination[i] = (byte)((source & 255) + Multiply(destination[i], inverse));
            destination[i + 1] = (byte)(((source >> 8) & 255) + Multiply(destination[i + 1], inverse));
            destination[i + 2] = (byte)(((source >> 16) & 255) + Multiply(destination[i + 2], inverse));
            destination[i + 3] = (byte)(alpha + Multiply(destination[i + 3], inverse));
        }
    }

    internal static uint Multiply(uint component, uint alpha) => ((component * alpha) + 127) / 255;

    internal static void BlendCoverage(Span<byte> destination, ReadOnlySpan<byte> coverage, uint source,
        TextCoverage.Plane? transfer = default)
    {
        ReadOnlySpan<byte> correction = default;
        int previousBackground = -1;
        for (int i = 0; i < coverage.Length; i++)
        {
            uint amount = coverage[i];
            if (amount == 0) { continue; }
            if (amount == 255)
            {
                // Coverage correction preserves this endpoint, so solid spans use the existing vector fill directly.
                int length = coverage[i..].IndexOfAnyExcept(byte.MaxValue);
                if (length < 0) { length = coverage.Length - i; }
                Fill(destination.Slice(i * 4, length * 4), source);
                i += length - 1;
                continue;
            }

            Span<byte> pixel = destination.Slice(i * 4, 4);
            if (transfer is not null && pixel[3] != 0)
            {
                int weighted = (pixel[2] * 54) + (pixel[1] * 183) + (pixel[0] * 19);
                int alpha = pixel[3];
                int luminance = alpha == 255 ? (weighted + 128) >> 8 : ((weighted * 255) + (alpha * 128)) / (alpha * 256);
                int background = luminance >> 1;
                if (background != previousBackground)
                {
                    correction = transfer.Row(background);
                    previousBackground = background;
                }
                amount = correction[(int)amount];
            }

            uint color = source;
            if (amount != 255)
            {
                color = Scale(source, amount);
            }

            if (BitConverter.IsLittleEndian)
            {
                ref uint target = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<byte, uint>(pixel));
                target = BlendPackedPixel(target, color, 255 - (color >> 24));
            }
            else { Fill(pixel, color); }
        }
    }

    internal static uint Scale(uint source, uint amount) => Multiply(source & 255, amount)
        | (Multiply((source >> 8) & 255, amount) << 8) | (Multiply((source >> 16) & 255, amount) << 16)
        | (Multiply(source >> 24, amount) << 24);

    private static void BlendPacked(Span<uint> pixels, uint source, uint inverse)
    {
        const uint Mask = 0x00FF00FF;
        const uint Rounding = 0x00800080;
        int i = 0;
        if (Vector.IsHardwareAccelerated && pixels.Length >= Vector<uint>.Count)
        {
            Vector<uint> mask = new(Mask);
            Vector<uint> rounding = new(Rounding);
            Vector<uint> factor = new(inverse);
            Vector<uint> foreground = new(source);
            int end = pixels.Length - Vector<uint>.Count;
            for (; i <= end; i += Vector<uint>.Count)
            {
                Vector<uint> background = new(pixels.Slice(i));
                Vector<uint> blueRed = ((background & mask) * factor) + rounding;
                Vector<uint> greenAlpha = (((background >> 8) & mask) * factor) + rounding;
                // Two independent 16-bit lanes fit each product. The fold divides by 255 with exact nearest rounding.
                blueRed = ((blueRed + ((blueRed >> 8) & mask)) >> 8) & mask;
                greenAlpha = ((greenAlpha + ((greenAlpha >> 8) & mask)) >> 8) & mask;
                Vector<uint> result = foreground + blueRed + (greenAlpha << 8);
                result.CopyTo(pixels.Slice(i));
            }
        }

        for (; i < pixels.Length; i++)
        {
            pixels[i] = BlendPackedPixel(pixels[i], source, inverse);
        }
    }

    private static uint BlendPackedPixel(uint background, uint source, uint inverse)
    {
        const uint Mask = 0x00FF00FF;
        const uint Rounding = 0x00800080;
        uint blueRed = ((background & Mask) * inverse) + Rounding;
        uint greenAlpha = (((background >> 8) & Mask) * inverse) + Rounding;
        blueRed = ((blueRed + ((blueRed >> 8) & Mask)) >> 8) & Mask;
        greenAlpha = ((greenAlpha + ((greenAlpha >> 8) & Mask)) >> 8) & Mask;
        return source + blueRed + (greenAlpha << 8);
    }
}
