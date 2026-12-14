using System.Drawing;

namespace SoloUI.Platform;

internal interface IDirectRasterSurface : IPlatformSurface
{
    // A successful borrow lasts until publication or cancellation, even if the surface closes during paint.
    // A busy or temporarily unavailable surface signals frame readiness when the caller may retry.
    bool TryAcquireRaster(PresentationTracker tracker, out RasterPixels pixels);
    void PrepareRaster(DamageRegion paint, ReadOnlySpan<RasterScroll> scrolls);
    bool TryPublishRaster();
    void CancelRaster();
}

internal readonly record struct RasterScroll(Rectangle Area, Point Offset)
{
    internal Rectangle Destination => new(
        Area.X + Math.Max(Offset.X, 0), Area.Y + Math.Max(Offset.Y, 0),
        Area.Width - Math.Abs(Offset.X), Area.Height - Math.Abs(Offset.Y));
}
