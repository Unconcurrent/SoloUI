using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

internal static class WaylandCursorPixels
{
    internal static void Prepare(ReadOnlySpan<byte> source, int width, int height, in WaylandCursorGeometry geometry,
        Span<byte> content, Span<byte> padded)
    {
        int contentLength = Bitmap.GetPixelLength(geometry.ContentSize.Width, geometry.ContentSize.Height);
        if (content.Length != contentLength || padded.Length != Bitmap.GetPixelLength(geometry.BufferSize.Width, geometry.BufferSize.Height)
            || content.Overlaps(padded) || source.Overlaps(padded))
        {
            throw new ArgumentException("Cursor preparation needs independent scratch buffers at the prepared extents.", nameof(padded));
        }

        BitmapResampling.ResizeTo(source, width, height, content, geometry.ContentSize.Width, geometry.ContentSize.Height);
        Pad(content, padded, geometry);
    }

    internal static void Pad(ReadOnlySpan<byte> content, Span<byte> padded, in WaylandCursorGeometry geometry)
    {
        if (content.Length != Bitmap.GetPixelLength(geometry.ContentSize.Width, geometry.ContentSize.Height) ||
            padded.Length != Bitmap.GetPixelLength(geometry.BufferSize.Width, geometry.BufferSize.Height) || content.Overlaps(padded))
        {
            throw new ArgumentException("Padding needs independent buffers at the prepared extents.", nameof(padded));
        }

        padded.Clear();
        int sourceStride = geometry.ContentSize.Width * 4;
        int stride = geometry.BufferSize.Width * 4;
        for (int row = 0; row < geometry.ContentSize.Height; row++)
        {
            int destination = (geometry.ContentOffset.Y + row) * stride + geometry.ContentOffset.X * 4;
            content.Slice(row * sourceStride, sourceStride).CopyTo(padded[destination..]);
        }
    }
}
