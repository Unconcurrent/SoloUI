using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

internal static class BitmapScrolling
{
    internal static void MovePixels(Bitmap image, Rectangle source, Point destination)
    {
        Span<byte> pixels = image.WritablePixels;
        ArgumentOutOfRangeException.ThrowIfNegative(source.Width);
        ArgumentOutOfRangeException.ThrowIfNegative(source.Height);
        long left = Math.Max(0L, Math.Max(-(long)source.X, -(long)destination.X));
        long top = Math.Max(0L, Math.Max(-(long)source.Y, -(long)destination.Y));
        long right = Math.Min(source.Width, Math.Min((long)image.Width - source.X, (long)image.Width - destination.X));
        long bottom = Math.Min(source.Height, Math.Min((long)image.Height - source.Y, (long)image.Height - destination.Y));
        if (right <= left || bottom <= top)
        {
            return;
        }

        int sourceX = (int)(source.X + left);
        int sourceY = (int)(source.Y + top);
        int targetX = (int)(destination.X + left);
        int targetY = (int)(destination.Y + top);
        int width = (int)(right - left) * 4;
        int height = (int)(bottom - top);
        // Row direction prevents vertically overlapping moves from destroying pixels still needed as source.
        int row = targetY > sourceY ? height - 1 : 0;
        int step = targetY > sourceY ? -1 : 1;
        if (targetY != sourceY)
        {
            // The clipped rows are disjoint within each copy. Row order protects the remaining source.
            ref byte first = ref MemoryMarshal.GetReference(pixels);
            int from = ((sourceY + row) * image.Stride) + (sourceX * 4);
            int to = ((targetY + row) * image.Stride) + (targetX * 4);
            int advance = step * image.Stride;
            for (int i = 0; i < height; i++, from += advance, to += advance)
            {
                ref byte target = ref Unsafe.Add(ref first, to);
                ref byte sourceRow = ref Unsafe.Add(ref first, from);
                if (OperatingSystem.IsBrowser()) { CopyRow(ref target, ref sourceRow, width); }
                else { Unsafe.CopyBlockUnaligned(ref target, ref sourceRow, (uint)width); }
            }
            return;
        }
        for (int i = 0; i < height; i++, row += step)
        {
            int from = ((sourceY + row) * image.Stride) + (sourceX * 4);
            int to = ((targetY + row) * image.Stride) + (targetX * 4);
            pixels.Slice(from, width).CopyTo(pixels.Slice(to, width));
        }
    }

    // Each clipped pair occupies different scanlines. Constant blocks let LLVM use vector
    // loads and stores instead of a variable length memmove call for each scanline.
    private static void CopyRow(ref byte target, ref byte source, int width)
    {
        int at = 0;
        for (; at <= width - 64; at += 64)
        {
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref target, at), ref Unsafe.Add(ref source, at), 64);
        }
        for (; at < width; at += 4)
        {
            Unsafe.CopyBlockUnaligned(ref Unsafe.Add(ref target, at), ref Unsafe.Add(ref source, at), 4);
        }
    }
}
