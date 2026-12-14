using System.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private void MaskCaptionCorners(SurfaceRoot root, float scale)
    {
        if (_image is not { } image || root.Root is not Window { CaptionCornerRadius: > 0 } window) { return; }

        int width = image.Width;
        float radius = Math.Min(window.CaptionCornerRadius * scale, Math.Min(width / 2, image.Height));
        int extent = (int)MathF.Ceiling(radius);
        var left = new Rectangle(0, 0, extent, extent);
        var right = new Rectangle(width - extent, 0, extent, extent);
        var pixels = image.WritablePixels;
        foreach (var region in root.Damage.Rectangles.Span)
        {
            MaskCorner(pixels, width, radius, Rectangle.Intersect(region, left), mirror: false);
            MaskCorner(pixels, width, radius, Rectangle.Intersect(region, right), mirror: true);
        }
    }

    private void MaskCorner(Span<byte> pixels, int width, float radius, Rectangle area, bool mirror)
    {
        for (int y = area.Top; y < area.Bottom; y++)
        {
            float dy = radius - y - 0.5f;
            for (int x = area.Left; x < area.Right; x++)
            {
                float dx = radius - (mirror ? width - x - 1 : x) - 0.5f;
                float coverage = radius + 0.5f - MathF.Sqrt(dx * dx + dy * dy);
                if (coverage >= 1) { continue; }
                int alpha = (int)(Math.Max(0, coverage) * 256);
                int offset = (y * width + x) * 4;
                if (StraightRgba)
                {
                    pixels[offset + 3] = (byte)((pixels[offset + 3] * alpha) >> 8);
                    continue;
                }
                pixels[offset] = (byte)((pixels[offset] * alpha) >> 8);
                pixels[offset + 1] = (byte)((pixels[offset + 1] * alpha) >> 8);
                pixels[offset + 2] = (byte)((pixels[offset + 2] * alpha) >> 8);
                pixels[offset + 3] = (byte)((pixels[offset + 3] * alpha) >> 8);
            }
        }
    }
}
