using System.Drawing;

namespace SoloUI.Platform.Wayland;

// Borrowed only for synchronous preparation. Cache entries retain the immutable
// owner and identity, never the span or a pointer that they later dereference.
internal readonly ref struct WaylandCursorSource(object owner, nint identity, ReadOnlySpan<byte> pixels,
    Size pixelSize, SizeF size, PointF hotSpot)
{
    internal object Owner { get; } = owner;

    internal nint Identity { get; } = identity;

    internal ReadOnlySpan<byte> Pixels { get; } = pixels;

    internal Size PixelSize { get; } = pixelSize;

    internal SizeF Size { get; } = size;

    internal PointF HotSpot { get; } = hotSpot;
}
