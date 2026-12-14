using System.Drawing;

namespace SoloUI.Export;

internal readonly record struct HtmlGeometry(SizeF Size, SizeF LayoutSize, Size Pixels, float RasterScale, double Fit)
{
    internal static HtmlGeometry Create(HtmlOptions options)
    {
        SizeF size = options.Size;
        SizeF layout = options.AuthoredSize ?? size;
        float scale = options.RasterScale;
        double width = Math.Ceiling(layout.Width * (double)scale);
        double height = Math.Ceiling(layout.Height * (double)scale);
        if (!Positive(size) || !Positive(layout) || !float.IsFinite(scale) || scale <= 0 ||
            !(width >= 1 && height >= 1 && width <= int.MaxValue && height <= int.MaxValue) || width * height > Array.MaxLength / 4)
        {
            throw new HtmlExportException(HtmlExportErrorKind.InvalidSettings,
                "HTML export needs positive, finite sizes and raster scale.");
        }

        double fit = Math.Min(size.Width / (double)layout.Width, size.Height / (double)layout.Height);
        return new(size, layout, new((int)width, (int)height), scale, fit);
    }

    private static bool Positive(SizeF size) =>
        float.IsFinite(size.Width) && float.IsFinite(size.Height) && size.Width > 0 && size.Height > 0;
}
