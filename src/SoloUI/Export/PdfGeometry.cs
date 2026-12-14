using System.Drawing;

namespace SoloUI.Export;

internal readonly record struct PdfGeometry(SizeF Paper, RectangleF Content, SizeF LayoutSize,
    PointF Origin, float PixelsPerDip, float PointsPerPixel, Size Pixels, RectangleF Footer)
{
    internal static PdfGeometry Create(PdfOptions options)
    {
        SizeF paper = new(options.Paper.WidthPoints, options.Paper.HeightPoints);
        var margin = options.MarginsPoints ?? new Thickness(36);
        if (!Positive(paper) || options.RasterDpi <= 0 || !Enum.IsDefined(options.Orientation) ||
            !Enum.IsDefined(options.Layout) || !Enum.IsDefined(options.PageNumbers))
        {
            throw Invalid();
        }
        if ((options.Orientation == PdfOrientation.Portrait && paper.Width > paper.Height) ||
            (options.Orientation == PdfOrientation.Landscape && paper.Width < paper.Height))
        {
            paper = new SizeF(paper.Height, paper.Width);
        }

        float footerHeight = options.PageNumbers == PdfPageNumbering.PageOfTotal ? 18 : 0;
        RectangleF content = new(margin.Left, margin.Top, paper.Width - margin.Horizontal,
            paper.Height - margin.Vertical - footerHeight);
        if (!Positive(content.Size)) { throw Invalid(); }
        SizeF layout = options.Layout == PdfPageLayout.Fit
            ? options.AuthoredSize.GetValueOrDefault()
            : new SizeF(content.Width / .75f, content.Height / .75f);
        if (!Positive(layout)) { throw Invalid(); }

        float pointsPerDip = options.Layout == PdfPageLayout.Fit
            ? Math.Min(content.Width / layout.Width, content.Height / layout.Height) : .75f;
        PointF origin = new(content.X + (content.Width - layout.Width * pointsPerDip) / 2,
            content.Y + (content.Height - layout.Height * pointsPerDip) / 2);
        float pointsPerPixel = 72f / options.RasterDpi;
        float scale = pointsPerDip / pointsPerPixel;
        double width = Math.Ceiling(layout.Width * (double)scale);
        double height = Math.Ceiling(layout.Height * (double)scale);
        if (!(width >= 1 && height >= 1 && width <= int.MaxValue && height <= int.MaxValue) ||
            width * height > Array.MaxLength / 4)
        {
            throw Invalid();
        }
        return new(paper, content, layout, origin, scale, pointsPerPixel, new((int)width, (int)height),
            new RectangleF(content.X, content.Bottom, content.Width, footerHeight));
    }

    private static bool Positive(SizeF size) =>
        float.IsFinite(size.Width) && float.IsFinite(size.Height) && size.Width > 0 && size.Height > 0;

    private static PdfExportException Invalid() =>
        new(PdfExportErrorKind.InvalidSettings, "The PDF needs positive finite dimensions and room inside the margins.");
}
