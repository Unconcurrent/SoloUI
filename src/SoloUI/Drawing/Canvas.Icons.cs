using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    internal const float CatalogueIconStrokeWidth = 1.75f;
    private MediaRasterCache? _icons;
    // Only immutable icons can be shared across replacement layer canvases. Leave bitmap crops local.
    internal MediaRasterCache? LayerIcons { get; init; }

    /// <summary>Fits immutable artwork into a centred, aspect-preserving logical icon box.</summary>
    /// <param name="icon">The shared bitmap or SVG artwork.</param>
    /// <param name="destination">The nonnegative logical icon box.</param>
    /// <param name="color">Resolves SVG currentColor; explicit artwork colours stay unchanged. Empty is invalid.</param>
    public void DrawIcon(Icon icon, RectangleF destination, Color color)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(icon);
        PixelGeometry.Validate(destination);
        _ = PixelOperations.Premultiply(color);
        var (left, top, right, bottom) = PixelGeometry.SnapEdges(destination, _origin, _scale);
        double width = right - left;
        double height = bottom - top;
        Rectangle clip = RasterBounds;
        if (width <= 0 || height <= 0 || right <= clip.Left || left >= clip.Right
            || bottom <= clip.Top || top >= clip.Bottom) { return; }
        if (ExportTarget is { } capture)
        {
            capture.RecordIcon(this, icon, RectangleF.FromLTRB((float)left, (float)top, (float)right, (float)bottom));
            DrawIconArtwork(icon, left, top, width, height, _scale, color, recordOnly: true);
            capture.AddLink(RectangleF.Intersect(ExportBounds, RectangleF.FromLTRB((float)left, (float)top, (float)right, (float)bottom)));
            if (ExportCapture is not null) { return; }

            var watch = PdfObservation;
            PdfObservation = null;
            try { DrawIconToRaster(icon, left, top, right, bottom, color); }
            finally { PdfObservation = watch; }
        }
        else
        {
            DrawIconToRaster(icon, left, top, right, bottom, color);
        }
    }

    private void DrawIconToRaster(Icon icon, double left, double top, double right, double bottom, Color color)
    {
        double width = right - left;
        double height = bottom - top;
        Bitmap? cached = width <= int.MaxValue && height <= int.MaxValue
            ? (LayerIcons ?? (_icons ??= new())).GetIcon(icon, (int)width, (int)height, _scale, color)
            : null;
        if (cached is null)
        {
            DrawIconArtwork(icon, left, top, width, height, _scale, color);
            return;
        }
        DrawRasterImage(cached, LayoutRounding.RoundPhysical(left), LayoutRounding.RoundPhysical(top),
            LayoutRounding.RoundPhysical(right), LayoutRounding.RoundPhysical(bottom));
    }

    internal void DrawIconArtwork(Icon icon, double left, double top, double width, double height, float scale, Color color,
        bool recordOnly = false)
    {
        double unit = Math.Min(width / icon.Size.Width, height / icon.Size.Height);
        double x = (left + (width / 2)) - (icon.Size.Width * unit / 2);
        double y = (top + (height / 2)) - (icon.Size.Height * unit / 2);
        if (icon.Image is { } bitmap)
        {
            // This private path also serves oversized, uncached artwork without another image allocation.
            DrawImagePhysical(bitmap, new(0, 0, bitmap.Width, bitmap.Height), LayoutRounding.NearestPhysical(x),
                LayoutRounding.NearestPhysical(y), LayoutRounding.NearestPhysical(x + (bitmap.Width * unit)),
                LayoutRounding.NearestPhysical(y + (bitmap.Height * unit)), ImageSampling.Default, recordOnly: recordOnly);
            return;
        }
        if (icon.Vector is not { } vector) { return; }
        DeviceTransform viewport = new(unit, 0, 0, unit, x - (vector.ViewBox.X * unit), y - (vector.ViewBox.Y * unit));
        foreach (SvgElement element in vector.Elements)
        {
            DeviceTransform transform = DeviceTransform.Multiply(viewport, element.Transform);
            SvgStyle style = element.Style;
            if (!style.Fill.None)
            {
                uint fill = PixelOperations.Premultiply(style.Fill.Resolve(color, style.CurrentColor, style.FillOpacity));
                _paths.DrawSvg(this, element.Path, transform, fill, style.Rule, 0, style.Cap, style.Join, recordOnly);
            }
            if (!style.Stroke.None && style.Width > 0)
            {
                uint stroke = PixelOperations.Premultiply(style.Stroke.Resolve(color, style.CurrentColor, style.StrokeOpacity));
                double sourceWidth = icon.IsCatalogue ? CatalogueIconStrokeWidth * (double)scale / unit : style.Width;
                _paths.DrawSvg(this, element.Path, transform, stroke, FillRule.NonZero, sourceWidth, style.Cap, style.Join, recordOnly);
            }
        }
    }
}
