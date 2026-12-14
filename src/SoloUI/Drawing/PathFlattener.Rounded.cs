namespace SoloUI.Drawing;

internal sealed partial class PathFlattener
{
    internal void BuildRounded(RoundedRectangleGeometry shape)
    {
        SetOutputTransform(null);
        Edges.Clear();
        AppendRounded(shape.Left, shape.Top, shape.Right, shape.Bottom, shape.Radius);
        double inset = shape.StrokeWidth;
        if (inset > 0 && (2 * inset) < Math.Min(shape.Right - shape.Left, shape.Bottom - shape.Top))
        {
            AppendRounded(shape.Left + inset, shape.Top + inset, shape.Right - inset, shape.Bottom - inset,
                Math.Max(0, shape.Radius - inset));
        }

        Edges.Sort(static (left, right) => left.Top.CompareTo(right.Top));
    }

    private void AppendRounded(double left, double top, double right, double bottom, double radius)
    {
        DevicePoint first = new(left + radius, top);
        DevicePoint topRight = new(right - radius, top);
        DevicePoint rightTop = new(right, top + radius);
        DevicePoint rightBottom = new(right, bottom - radius);
        DevicePoint bottomRight = new(right - radius, bottom);
        DevicePoint bottomLeft = new(left + radius, bottom);
        DevicePoint leftBottom = new(left, bottom - radius);
        DevicePoint leftTop = new(left, top + radius);
        AddLine(first, topRight);
        Corner(topRight, rightTop, right - radius, top + radius, radius, -Math.PI / 2);
        AddLine(rightTop, rightBottom);
        Corner(rightBottom, bottomRight, right - radius, bottom - radius, radius, 0);
        AddLine(bottomRight, bottomLeft);
        Corner(bottomLeft, leftBottom, left + radius, bottom - radius, radius, Math.PI / 2);
        AddLine(leftBottom, leftTop);
        Corner(leftTop, first, left + radius, top + radius, radius, Math.PI);
    }

    private void Corner(DevicePoint start, DevicePoint end, double x, double y, double radius, double angle)
    {
        if (radius == 0) { AddLine(start, end); return; }
        AddArc(start, end, new EllipticalArc(x, y, radius, radius, 1, 0, angle, Math.PI / 2));
    }
}

internal readonly record struct RoundedRectangleGeometry(double Left, double Top, double Right, double Bottom,
    double Radius, double StrokeWidth);
