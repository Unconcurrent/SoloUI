using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

internal static partial class PixelOperations
{
    // The browser consumes straight RGBA bytes in little-endian WebAssembly memory.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SwapRedBlue(uint value) =>
        (value & 0xff00ff00u) | ((value & 255) << 16) | ((value >> 16) & 255);

    internal static void ToBitmapPixels(Span<byte> pixels)
    {
        foreach (ref uint pixel in MemoryMarshal.Cast<byte, uint>(pixels))
        {
            uint alpha = pixel >> 24;
            pixel = SwapRedBlue(alpha == 255 ? pixel : Scale(pixel | 0xff000000u, alpha));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint BlendStraight(uint background, uint source)
    {
        uint alpha = source >> 24;
        if (alpha == 255) { return SwapRedBlue(source); }
        if (alpha == 0) { return background; }
        uint targetAlpha = background >> 24;
        if (targetAlpha == 255) { return BlendPackedPixel(background, SwapRedBlue(source), 255 - alpha); }
        uint result = BlendPackedPixel(Scale(background | 0xff000000u, targetAlpha), SwapRedBlue(source), 255 - alpha);
        uint opacity = result >> 24;
        return Straight(result & 255, opacity) | ((uint)Straight((result >> 8) & 255, opacity) << 8)
            | ((uint)Straight((result >> 16) & 255, opacity) << 16) | (opacity << 24);
    }

    internal static void FillTarget(Span<byte> destination, uint source, bool straightRgba)
    {
        if (!straightRgba) { Fill(destination, source); return; }
        if (source >> 24 == 255) { Fill(destination, SwapRedBlue(source)); return; }
        foreach (ref uint pixel in MemoryMarshal.Cast<byte, uint>(destination))
        {
            pixel = BlendStraight(pixel, source);
        }
    }
}

public sealed partial class Canvas
{
    private void BlendBitmapRow(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        if (!StraightRgba) { PixelOperations.BlendPixels(destination, source); return; }
        var target = MemoryMarshal.Cast<byte, uint>(destination);
        var input = MemoryMarshal.Cast<byte, uint>(source);
        for (int i = 0; i < target.Length; i++)
        {
            target[i] = PixelOperations.BlendStraight(target[i], input[i]);
        }
    }
}
