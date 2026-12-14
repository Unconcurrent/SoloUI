using System.Drawing;

namespace SoloUI.Platform;

// The owner keeps this storage locked for the entire synchronous borrow.
internal readonly unsafe struct RasterPixels(nint address, Size size, int stride)
{
    public bool IsEmpty => address == 0;
    public Size Size => size;
    public int Stride => stride;
    public Span<byte> Bytes => new((void*)address, checked(stride * size.Height));

    public void Clear(ReadOnlySpan<Rectangle> rectangles) => Clear(Bytes, stride, rectangles);

    internal static void Clear(Span<byte> bytes, int stride, ReadOnlySpan<Rectangle> rectangles)
    {
        foreach (var rect in rectangles)
        {
            int length = rect.Width * 4;
            for (int y = rect.Top; y < rect.Bottom; y++)
            {
                bytes.Slice(y * stride + rect.X * 4, length).Clear();
            }
        }
    }

    public void CopyFrom(ReadOnlySpan<byte> source, int sourceStride, Rectangle area, Point destination)
    {
        var target = Bytes;
        int length = area.Width * 4;
        int sourceOffset = area.Y * sourceStride + area.X * 4;
        int targetOffset = destination.Y * stride + destination.X * 4;
        for (int y = 0; y < area.Height; y++)
        {
            source.Slice(sourceOffset, length).CopyTo(target.Slice(targetOffset, length));
            sourceOffset += sourceStride;
            targetOffset += stride;
        }
    }
}
