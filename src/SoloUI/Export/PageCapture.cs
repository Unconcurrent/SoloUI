using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Export;

internal abstract class PageCapture
{
    protected Control? Control { get; private set; }
    internal string? ControlName => Control is { } control
        ? (string.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name) : null;

    internal virtual bool IsRecording => true;
    internal virtual void EnterControl(Control control) => Control = control;
    internal virtual void RecordIcon(Canvas canvas, Icon icon, RectangleF bounds) { }

    internal abstract void Fill(Rectangle rectangle, uint color);
    internal abstract void Image(Bitmap image, Rectangle placement, Rectangle clip, bool link = false);
    internal abstract void AddLink(RectangleF clip);
    internal abstract void Path(Rectangle clip, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width = 0, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter);
    internal abstract void StrokeLine(Rectangle clip, DevicePoint start, DevicePoint end, uint color, double width);
    internal abstract void Rounded(Rectangle clip, in RoundedRectangleGeometry shape, uint color);
    internal abstract void Ellipse(Rectangle clip, DevicePoint center, double x, double y, uint color, double width);
    internal abstract void DrawLine(Canvas canvas, ReadOnlySpan<char> source, ReadOnlySpan<TextRunGlyph> glyphs,
        ReadOnlySpan<TextRunCluster> clusters, double x, double top, double baseline, double width, double height,
        uint ink, bool trimmed, double horizontalScale = 1);
    internal abstract Exception Unsupported(string description);
    internal virtual void CannotRecord(string description) => throw Unsupported(description);

    protected static byte Straight(uint premultiplied, uint alpha) =>
        alpha == 0 ? (byte)0 : (byte)Math.Min(255u, (premultiplied * 255 + alpha / 2) / alpha);

    internal void PaintRaster(Control control, in PaintContext context, VisualPart? part = null)
    {
        var source = context.Canvas;
        Rectangle clip = source.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (part?.PaintBounds is { } declared)
        {
            clip = Rectangle.Intersect(clip, source.Snap(declared));
            if (clip.Width <= 0 || clip.Height <= 0) { return; }
        }
        using var image = new Bitmap(clip.Width, clip.Height);
        var text = source.Text ?? throw Unsupported("Custom export painting needs a text renderer.");
        var raster = new Canvas(image, text);
        var origin = source.PhysicalOrigin;
        raster.BeginPaintAt(new PhysicalPoint(origin.X - clip.X, origin.Y - clip.Y), source.Scale, new[]
        {
            new Rectangle(Point.Empty, clip.Size),
        });
        try
        {
            var damage = new RectangleF((clip.X - origin.X) / source.Scale, (clip.Y - origin.Y) / source.Scale,
                clip.Width / source.Scale, clip.Height / source.Scale);
            var rasterContext = new PaintContext(raster, damage, context.Theme, context.State, context.Font);
            PaintOriginal(control, rasterContext, part);
            raster.EndPaint();
            Image(image, clip, clip);
        }
        finally { raster.AbortPaint(); }
    }

    protected static void PaintOriginal(Control control, in PaintContext context, VisualPart? part)
    {
        if (part is null) { control.PaintForFrame(context); }
        else { part.Paint(context); }
    }
}
