using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

internal static partial class PixelOperations
{
    internal static void BlendPixels(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        int offset = 0;
        if (BitConverter.IsLittleEndian && Vector.IsHardwareAccelerated)
        {
            const uint Mask = 0x00FF00FF;
            Vector<uint> mask = new(Mask);
            Vector<uint> rounding = new(0x00800080);
            Vector<uint> full = new(255);
            Vector<uint> alphaMask = new(0xFF000000);
            int bytes = Vector<uint>.Count * 4;
            for (; offset <= source.Length - bytes; offset += bytes)
            {
                Vector<uint> foreground = new(MemoryMarshal.Cast<byte, uint>(source.Slice(offset, bytes)));
                if (Vector.EqualsAll(foreground & alphaMask, alphaMask))
                {
                    foreground.CopyTo(MemoryMarshal.Cast<byte, uint>(destination.Slice(offset, bytes)));
                    continue;
                }

                Vector<uint> background = new(MemoryMarshal.Cast<byte, uint>(destination.Slice(offset, bytes)));
                Vector<uint> inverse = full - (foreground >> 24);
                Vector<uint> blueRed = ((background & mask) * inverse) + rounding;
                Vector<uint> greenAlpha = (((background >> 8) & mask) * inverse) + rounding;
                blueRed = ((blueRed + ((blueRed >> 8) & mask)) >> 8) & mask;
                greenAlpha = ((greenAlpha + ((greenAlpha >> 8) & mask)) >> 8) & mask;
                Vector<uint> result = foreground + blueRed + (greenAlpha << 8);
                result.CopyTo(MemoryMarshal.Cast<byte, uint>(destination.Slice(offset, bytes)));
            }
        }

        for (; offset < source.Length; offset += 4)
        {
            uint pixel = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset, 4));
            Fill(destination.Slice(offset, 4), pixel);
        }
    }
}
