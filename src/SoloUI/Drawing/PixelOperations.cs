using SoloUI.Text;
using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Fill(Span<byte> destination, uint source)
    {
        uint alpha = source >> 24;
        if (alpha == 0)
        {
            return;
        }

        if (alpha == 255)
        {
            if (source == uint.MaxValue && !destination.IsEmpty)
            {
                // The browser can fill a large uniform region directly in the pinned heap view.
                if (OperatingSystem.IsBrowser() && destination.Length >= 4096 && Platform.Browser.BrowserInterop.Current is not null)
                {
                    Platform.Browser.BrowserInterop.FillBytes(destination, byte.MaxValue);
                    return;
                }
                Unsafe.InitBlockUnaligned(ref MemoryMarshal.GetReference(destination), byte.MaxValue, (uint)destination.Length);
                return;
            }
            uint storage = BitConverter.IsLittleEndian ? source : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(source);
            if (OperatingSystem.IsBrowser() && destination.Length >= 16)
            {
                var groups = MemoryMarshal.Cast<byte, PixelGroup>(destination);
                // Seed a short vector run, then let WebAssembly copy the packed pixels in bulk.
                // Each copy uses disjoint ranges and the scalar tail still handles partial groups.
                int filled = Math.Min(groups.Length, 64);
                groups[..filled].Fill(new(storage, storage, storage, storage));
                while (filled < groups.Length)
                {
                    int count = Math.Min(filled, groups.Length - filled);
                    groups[..count].CopyTo(groups[filled..]);
                    filled += count;
                }
                destination = destination[(destination.Length & ~15)..];
            }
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void BlendCoverage(Span<byte> destination, ReadOnlySpan<byte> coverage, uint source,
        TextCoverage.Plane? transfer = default, bool straightRgba = false)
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
                FillTarget(destination.Slice(i * 4, length * 4), source, straightRgba);
                i += length - 1;
                continue;
            }

            Span<byte> pixel = destination.Slice(i * 4, 4);
            if (transfer is not null && pixel[3] != 0)
            {
                int weighted = (pixel[2] * 54) + (pixel[1] * 183) + (pixel[0] * 19);
                int alpha = pixel[3];
                if (straightRgba)
                {
                    weighted = (int)((Multiply(pixel[0], (uint)alpha) * 54) + (Multiply(pixel[1], (uint)alpha) * 183)
                        + (Multiply(pixel[2], (uint)alpha) * 19));
                }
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
                target = straightRgba ? BlendStraight(target, color) : BlendPackedPixel(target, color, 255 - (color >> 24));
            }
            else { Fill(pixel, color); }
        }
    }

    internal static uint Scale(uint source, uint amount) => Multiply(source & 255, amount)
        | (Multiply((source >> 8) & 255, amount) << 8) | (Multiply((source >> 16) & 255, amount) << 16)
        | (Multiply(source >> 24, amount) << 24);

    // The WebAssembly LLVM backend can combine independent lanes within one borrowed block.
    // A span indexed one pixel at a time incurs a separate address check for each lane.
    private readonly record struct PixelGroup(uint A, uint B, uint C, uint D);

    private static void BlendGroups(Span<uint> pixels, uint source, uint inverse)
    {
        Span<byte> data = MemoryMarshal.AsBytes(pixels);
        for (int i = 0; i <= data.Length - 16; i += 16)
        {
            var group = MemoryMarshal.Read<PixelGroup>(data[i..]);
            group = new(BlendPackedPixel(group.A, source, inverse), BlendPackedPixel(group.B, source, inverse),
                BlendPackedPixel(group.C, source, inverse), BlendPackedPixel(group.D, source, inverse));
            MemoryMarshal.Write(data[i..], in group);
        }
    }

    private static void BlendPacked(Span<uint> pixels, uint source, uint inverse)
    {
        const uint Mask = 0x00FF00FF;
        const uint Rounding = 0x00800080;
        int i = 0;
        if (OperatingSystem.IsBrowser() && pixels.Length >= 4)
        {
            BlendGroups(pixels, source, inverse);
            i = pixels.Length & ~3;
        }
        else if (Vector.IsHardwareAccelerated && pixels.Length >= Vector<uint>.Count)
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
