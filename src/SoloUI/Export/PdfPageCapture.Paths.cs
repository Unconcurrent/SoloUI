using System.Drawing;
using SoloUI.Drawing;
using static SoloUI.Export.PdfObjects;

namespace SoloUI.Export;

internal sealed partial class PdfPageCapture
{
    internal override void Path(Rectangle clip, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width = 0, LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        BeginClip(clip);
        Command($"""
            {Number(transform.A)} {Number(transform.B)} {Number(transform.C)} {Number(transform.D)}
            {Number(transform.E)} {Number(transform.F)} cm
            """);
        SetColor(color, stroke: width > 0);
        var current = default(DevicePoint);
        var initial = current;
        foreach (ref readonly var segment in path.Segments)
        {
            DevicePoint first = new(segment.First.X, segment.First.Y);
            DevicePoint second = new(segment.Second.X, segment.Second.Y);
            switch (segment.Kind)
            {
                case PathSegmentKind.Move:
                    Command($"{Coordinates(first)} m");
                    current = initial = first;
                    break;
                case PathSegmentKind.Line:
                    Command($"{Coordinates(first)} l");
                    current = first;
                    break;
                case PathSegmentKind.Quadratic:
                    Curve(Interpolate(current, first, 2d / 3), Interpolate(second, first, 2d / 3), second);
                    current = second;
                    break;
                case PathSegmentKind.Cubic:
                    DevicePoint third = new(segment.Third.X, segment.Third.Y);
                    Curve(first, second, third);
                    current = third;
                    break;
                case PathSegmentKind.Arc:
                    if (current == first) { break; }
                    if (segment.Radii.Width > 0 && segment.Radii.Height > 0)
                    {
                        AppendArc(EllipticalArc.Create(current, first, segment, 1));
                    }
                    else { Command($"{Coordinates(first)} l"); }
                    current = first;
                    break;
                case PathSegmentKind.Close:
                    _content.Append("h\n");
                    current = initial;
                    break;
            }
        }
        if (width > 0)
        {
            int lineCap = cap switch { LineCap.Round => 1, LineCap.Square => 2, _ => 0 };
            int lineJoin = join switch { LineJoin.Round => 1, LineJoin.Bevel => 2, _ => 0 };
            Command($"{Number(width)} w {lineCap} J {lineJoin} j 4 M S Q");
        }
        else { _content.Append(rule == FillRule.EvenOdd ? "f* Q\n" : "f Q\n"); }
    }

    internal override void StrokeLine(Rectangle clip, DevicePoint start, DevicePoint end, uint color, double width)
    {
        BeginClip(clip);
        SetColor(color, stroke: true);
        Command($"{Number(width)} w {Coordinates(start)} m {Coordinates(end)} l S Q");
    }

    internal override void Rounded(Rectangle clip, in RoundedRectangleGeometry shape, uint color)
    {
        BeginClip(clip);
        SetColor(color);
        RoundedOutline(shape.Left, shape.Top, shape.Right, shape.Bottom, shape.Radius);
        double inset = shape.StrokeWidth;
        if (inset > 0 && 2 * inset < Math.Min(shape.Right - shape.Left, shape.Bottom - shape.Top))
        {
            RoundedOutline(shape.Left + inset, shape.Top + inset, shape.Right - inset, shape.Bottom - inset,
                Math.Max(0, shape.Radius - inset));
        }
        _content.Append("f* Q\n");
    }

    private void RoundedOutline(double left, double top, double right, double bottom, double radius)
    {
        if (radius <= 0)
        {
            Command($"{Number(left)} {Number(top)} {Number(right - left)} {Number(bottom - top)} re");
            return;
        }
        Command($"{Number(left + radius)} {Number(top)} m {Number(right - radius)} {Number(top)} l");
        AppendArc(new(right - radius, top + radius, radius, radius, 1, 0, -Math.PI / 2, Math.PI / 2));
        Command($"{Number(right)} {Number(bottom - radius)} l");
        AppendArc(new(right - radius, bottom - radius, radius, radius, 1, 0, 0, Math.PI / 2));
        Command($"{Number(left + radius)} {Number(bottom)} l");
        AppendArc(new(left + radius, bottom - radius, radius, radius, 1, 0, Math.PI / 2, Math.PI / 2));
        Command($"{Number(left)} {Number(top + radius)} l");
        AppendArc(new(left + radius, top + radius, radius, radius, 1, 0, Math.PI, Math.PI / 2));
        _content.Append("h\n");
    }

    internal override void Ellipse(Rectangle clip, DevicePoint center, double x, double y, uint color, double width)
    {
        BeginClip(clip);
        SetColor(color, stroke: width > 0);
        EllipseOutline(center, x, y);
        if (width > 0) { Command($"{Number(width)} w S Q"); }
        else { _content.Append("f Q\n"); }
    }

    private void EllipseOutline(DevicePoint center, double x, double y)
    {
        Command($"{Number(center.X + x)} {Number(center.Y)} m");
        AppendArc(new(center.X, center.Y, x, y, 1, 0, 0, Math.Tau));
        _content.Append("h\n");
    }

    private void AppendArc(in EllipticalArc arc)
    {
        int count = Math.Max(1, (int)Math.Ceiling(Math.Abs(arc.Sweep) / (Math.PI / 2)));
        double increment = arc.Sweep / count;
        double amount = 4d / 3 * Math.Tan(increment / 4);
        for (int index = 0; index < count; index++)
        {
            double start = arc.Start + index * increment;
            double end = start + increment;
            DevicePoint first = arc.At(start);
            DevicePoint last = arc.At(end);
            DevicePoint firstTangent = Tangent(arc, start);
            DevicePoint lastTangent = Tangent(arc, end);
            Curve(new(first.X + amount * firstTangent.X, first.Y + amount * firstTangent.Y),
                new(last.X - amount * lastTangent.X, last.Y - amount * lastTangent.Y), last);
        }
    }

    private static DevicePoint Tangent(in EllipticalArc arc, double angle)
    {
        double x = -arc.RadiusX * Math.Sin(angle);
        double y = arc.RadiusY * Math.Cos(angle);
        return new(arc.Cosine * x - arc.Sine * y, arc.Sine * x + arc.Cosine * y);
    }

    private void Curve(DevicePoint first, DevicePoint second, DevicePoint end) =>
        Command($"{Coordinates(first)} {Coordinates(second)} {Coordinates(end)} c");

    private static string Coordinates(DevicePoint point) => $"{Number(point.X)} {Number(point.Y)}";

    private static DevicePoint Interpolate(DevicePoint a, DevicePoint b, double fraction) =>
        new(a.X + (b.X - a.X) * fraction, a.Y + (b.Y - a.Y) * fraction);
}
