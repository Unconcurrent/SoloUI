using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Export;

internal sealed class PaintObservationPair(PageCapture first, PageCapture second) : PageCapture
{
    internal override bool IsRecording => first.IsRecording || second.IsRecording;

    internal override void EnterControl(Control control)
    {
        first.EnterControl(control);
        second.EnterControl(control);
    }

    internal override void RecordIcon(Canvas canvas, Icon icon, RectangleF bounds)
    {
        if (first.IsRecording) { first.RecordIcon(canvas, icon, bounds); }
        if (second.IsRecording) { second.RecordIcon(canvas, icon, bounds); }
    }

    internal override void Fill(Rectangle rectangle, uint color)
    {
        if (first.IsRecording) { first.Fill(rectangle, color); }
        if (second.IsRecording) { second.Fill(rectangle, color); }
    }

    internal override void Image(Bitmap image, Rectangle placement, Rectangle clip, bool link = false)
    {
        if (first.IsRecording) { first.Image(image, placement, clip, link); }
        if (second.IsRecording) { second.Image(image, placement, clip, link); }
    }

    internal override void AddLink(RectangleF clip)
    {
        if (first.IsRecording) { first.AddLink(clip); }
        if (second.IsRecording) { second.AddLink(clip); }
    }

    internal override void Path(Rectangle clip, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width = 0, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        if (first.IsRecording) { first.Path(clip, path, transform, color, rule, width, cap, join); }
        if (second.IsRecording) { second.Path(clip, path, transform, color, rule, width, cap, join); }
    }

    internal override void StrokeLine(Rectangle clip, DevicePoint start, DevicePoint end, uint color, double width)
    {
        if (first.IsRecording) { first.StrokeLine(clip, start, end, color, width); }
        if (second.IsRecording) { second.StrokeLine(clip, start, end, color, width); }
    }

    internal override void Rounded(Rectangle clip, in RoundedRectangleGeometry shape, uint color)
    {
        if (first.IsRecording) { first.Rounded(clip, shape, color); }
        if (second.IsRecording) { second.Rounded(clip, shape, color); }
    }

    internal override void Ellipse(Rectangle clip, DevicePoint center, double x, double y, uint color, double width)
    {
        if (first.IsRecording) { first.Ellipse(clip, center, x, y, color, width); }
        if (second.IsRecording) { second.Ellipse(clip, center, x, y, color, width); }
    }

    internal override void DrawLine(Canvas canvas, ReadOnlySpan<char> source, ReadOnlySpan<TextRunGlyph> glyphs,
        ReadOnlySpan<TextRunCluster> clusters, double x, double top, double baseline, double width, double height,
        uint ink, bool trimmed, double horizontalScale = 1, string? originalText = null)
    {
        if (first.IsRecording)
        { first.DrawLine(canvas, source, glyphs, clusters, x, top, baseline, width, height, ink, trimmed, horizontalScale, originalText); }
        if (second.IsRecording)
        { second.DrawLine(canvas, source, glyphs, clusters, x, top, baseline, width, height, ink, trimmed, horizontalScale, originalText); }
    }

    internal override Exception Unsupported(string description) => first.Unsupported(description);
    internal override void CannotRecord(string description)
    {
        if (first.IsRecording) { first.CannotRecord(description); }
        if (second.IsRecording) { second.CannotRecord(description); }
    }
}

internal sealed partial class PdfPageCapture
{
    internal override bool IsRecording => ObservationFailure is null;
}
