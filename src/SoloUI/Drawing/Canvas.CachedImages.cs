using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    internal void DrawCachedImage(Bitmap source, RectangleF bounds, ImageSizing sizing, Color background, float disabledAmount)
    {
        EnsurePainting();
        source.VerifyAlive();
        var (left, top, right, bottom) = PixelGeometry.RoundBounds(bounds, _origin, _scale);
        long width = (long)right - left;
        long height = (long)bottom - top;
        if (width <= 0 || height <= 0) { return; }
        var visible = RasterBounds;
        int x = Math.Max(left, visible.Left), y = Math.Max(top, visible.Top);
        int endX = Math.Min(right, visible.Right), endY = Math.Min(bottom, visible.Bottom);
        if (endX <= x || endY <= y) { return; }
        Bitmap? image = null;
        if (width <= int.MaxValue && height <= int.MaxValue)
        {
            var crop = new Rectangle(x - left, y - top, endX - x, endY - y);
            image = (_icons ??= new()).GetImage(source, (int)width, (int)height, crop, _scale, sizing, background, disabledAmount);
        }
        if (image is not null) { DrawRasterImage(image, x, y, endX, endY); }
        else
        {
            using ClipScope clip = Clip(bounds);
            DrawImageArtwork(source, left, top, width, height, _scale, sizing, background, disabledAmount);
        }
    }

    private void DrawRasterImage(Bitmap image, int left, int top, int right, int bottom)
    {
        Rectangle clip = Rectangle.Intersect(RasterBounds, Rectangle.FromLTRB(left, top, right, bottom));
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (ExportTarget is { } capture)
        {
            capture.Image(image, Rectangle.FromLTRB(left, top, right, bottom), Rectangle.Intersect(clip, ExportBounds), link: true);
            if (ExportCapture is not null) { return; }
        }

        var source = image.Pixels;
        var destination = TargetPixels;
        int sourceStride = image.Stride;
        int targetStride = TargetStride;
        // Damage rectangles do not overlap. Clip the image once per rectangle before blending its rows.
        foreach (var damage in _damage.Span)
        {
            var region = Rectangle.Intersect(clip, damage);
            if (region.Width <= 0 || region.Height <= 0) { continue; }
            int sourceOffset = ((region.Top - top) * sourceStride) + ((region.Left - left) * 4);
            int targetOffset = (region.Top * targetStride) + (region.Left * 4);
            int length = region.Width * 4;
            for (var y = 0; y < region.Height; y++)
            {
                PixelOperations.BlendPixels(destination.Slice(targetOffset, length), source.Slice(sourceOffset, length));
                sourceOffset += sourceStride;
                targetOffset += targetStride;
            }
        }
    }

    internal void DrawImageArtwork(Bitmap source, double left, double top, double width, double height,
        float scale, ImageSizing sizing, Color background, float amount)
    {
        double x = left;
        double y = top;
        double w = width;
        double h = height;
        if (sizing == ImageSizing.Original) { w = source.Width * (double)scale; h = source.Height * (double)scale; }
        else if (sizing is ImageSizing.Fit or ImageSizing.Fill)
        {
            double ratio = sizing == ImageSizing.Fit ? Math.Min(width / source.Width, height / source.Height)
                : Math.Max(width / source.Width, height / source.Height);
            w = source.Width * ratio;
            h = source.Height * ratio;
            x = (left + (width / 2)) - (w / 2);
            y = (top + (height / 2)) - (h / 2);
        }
        DrawImagePhysical(source, new(0, 0, source.Width, source.Height), LayoutRounding.NearestPhysical(x),
            LayoutRounding.NearestPhysical(y), LayoutRounding.NearestPhysical(x + w), LayoutRounding.NearestPhysical(y + h),
            ImageSampling.Default, background, amount);
    }
}
