using System.Drawing;
using SoloUI.Drawing;
using static SoloUI.Export.HtmlDocument;

namespace SoloUI.Export;

internal sealed partial class HtmlPageCapture
{
    internal override void Path(Rectangle clip, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width = 0, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        OpenDrawing(clip);
        string matrix = $"{Number(transform.A)} {Number(transform.B)} {Number(transform.C)} "
            + $"{Number(transform.D)} {Number(transform.E)} {Number(transform.F)}";
        Append($"<path transform=\"matrix({matrix})\" d=\"");
        foreach (ref readonly var segment in path.Segments)
        {
            string first = Point(segment.First);
            switch (segment.Kind)
            {
                case PathSegmentKind.Move: Append($"M{first} "); break;
                case PathSegmentKind.Line: Append($"L{first} "); break;
                case PathSegmentKind.Quadratic: Append($"Q{first} {Point(segment.Second)} "); break;
                case PathSegmentKind.Cubic: Append($"C{first} {Point(segment.Second)} {Point(segment.Third)} "); break;
                case PathSegmentKind.Arc:
                    string radii = $"{Number(segment.Radii.Width)} {Number(segment.Radii.Height)}";
                    Append($"A{radii} {Number(segment.Rotation)} {(segment.LargeArc ? 1 : 0)} {(segment.Sweep ? 1 : 0)} {first} ");
                    break;
                case PathSegmentKind.Close: _content.Append("Z "); break;
            }
        }
        Append($"\" {ShapePaint(color, width, rule, cap, join)}/>");
    }

    internal override void StrokeLine(Rectangle clip, DevicePoint start, DevicePoint end, uint color, double width)
    {
        OpenDrawing(clip);
        string attributes = $"x1=\"{Number(start.X)}\" y1=\"{Number(start.Y)}\" x2=\"{Number(end.X)}\" y2=\"{Number(end.Y)}\"";
        Append($"<line {attributes} {ShapePaint(color, width)}/>");
    }

    internal override void Ellipse(Rectangle clip, DevicePoint center, double x, double y, uint color, double width)
    {
        OpenDrawing(clip);
        string radii = $"rx=\"{Number(x)}\" ry=\"{Number(y)}\"";
        Append($"<ellipse cx=\"{Number(center.X)}\" cy=\"{Number(center.Y)}\" {radii} {ShapePaint(color, width)}/>");
    }

    internal override void Rounded(Rectangle clip, in RoundedRectangleGeometry shape, uint color)
    {
        OpenDrawing(clip);
        double inset = shape.StrokeWidth;
        double width = shape.Right - shape.Left;
        double height = shape.Bottom - shape.Top;
        if (inset <= 0 || 2 * inset >= Math.Min(width, height))
        {
            string box = SvgBox(shape.Left, shape.Top, width, height);
            Append($"<rect {box} rx=\"{Number(shape.Radius)}\" fill=\"{ColorValue(color)}\"/>");
            return;
        }

        _content.Append("<path d=\"");
        RoundedOutline(shape.Left, shape.Top, shape.Right, shape.Bottom, shape.Radius);
        RoundedOutline(shape.Left + inset, shape.Top + inset, shape.Right - inset, shape.Bottom - inset,
            Math.Max(0, shape.Radius - inset));
        Append($"\" fill=\"{ColorValue(color)}\" fill-rule=\"evenodd\"/>");
    }

    private void RoundedOutline(double left, double top, double right, double bottom, double radius)
    {
        string arc = $"A{Number(radius)} {Number(radius)} 0 0 1";
        Append($"M{Number(left + radius)} {Number(top)} H{Number(right - radius)} ");
        Append($"{arc} {Number(right)} {Number(top + radius)} V{Number(bottom - radius)} ");
        Append($"{arc} {Number(right - radius)} {Number(bottom)} H{Number(left + radius)} ");
        Append($"{arc} {Number(left)} {Number(bottom - radius)} V{Number(top + radius)} ");
        Append($"{arc} {Number(left + radius)} {Number(top)} Z ");
    }

    private static string ShapePaint(uint color, double width, FillRule rule = FillRule.NonZero,
        LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        string paint = ColorValue(color);
        if (width <= 0)
        {
            return $"fill=\"{paint}\" fill-rule=\"{(rule == FillRule.EvenOdd ? "evenodd" : "nonzero")}\"";
        }
        string caps = cap switch { LineCap.Round => "round", LineCap.Square => "square", _ => "butt" };
        string joins = join switch { LineJoin.Round => "round", LineJoin.Bevel => "bevel", _ => "miter" };
        return $"fill=\"none\" stroke=\"{paint}\" stroke-width=\"{Number(width)}\" stroke-linecap=\"{caps}\" stroke-linejoin=\"{joins}\"";
    }

    private static string Point(PointF point) => $"{Number(point.X)} {Number(point.Y)}";
}
