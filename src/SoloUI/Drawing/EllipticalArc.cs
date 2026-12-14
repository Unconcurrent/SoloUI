namespace SoloUI.Drawing;

internal readonly record struct EllipticalArc(
    double CenterX, double CenterY, double RadiusX, double RadiusY, double Cosine, double Sine, double Start, double Sweep)
{
    internal static EllipticalArc Create(DevicePoint start, DevicePoint end, PathSegment segment, double scale)
    {
        // SVG endpoint-to-center conversion and radii correction: https://www.w3.org/TR/SVG/implnote.html#ArcImplementationNotes
        double angle = segment.Rotation % 360 * (Math.PI / 180);
        double cosine = Math.Cos(angle);
        double sine = Math.Sin(angle);
        double deltaX = (start.X - end.X) / 2;
        double deltaY = (start.Y - end.Y) / 2;
        double x = (cosine * deltaX) + (sine * deltaY);
        double y = (-sine * deltaX) + (cosine * deltaY);
        double radiusX = (double)segment.Radii.Width * scale;
        double radiusY = (double)segment.Radii.Height * scale;
        double normalizedX = x / radiusX;
        double normalizedY = y / radiusY;
        double extent = (normalizedX * normalizedX) + (normalizedY * normalizedY);
        if (extent > 1)
        {
            double correction = Math.Sqrt(extent);
            radiusX *= correction;
            radiusY *= correction;
            normalizedX = x / radiusX;
            normalizedY = y / radiusY;
            extent = (normalizedX * normalizedX) + (normalizedY * normalizedY);
        }

        double factor = Math.Sqrt(Math.Max(0, (1 - extent) / extent));
        if (segment.LargeArc == segment.Sweep) { factor = -factor; }
        double centerLocalX = factor * radiusX * normalizedY;
        double centerLocalY = -factor * radiusY * normalizedX;
        double centerX = (cosine * centerLocalX) - (sine * centerLocalY) + ((start.X + end.X) / 2);
        double centerY = (sine * centerLocalX) + (cosine * centerLocalY) + ((start.Y + end.Y) / 2);
        double firstX = (x - centerLocalX) / radiusX;
        double firstY = (y - centerLocalY) / radiusY;
        double lastX = (-x - centerLocalX) / radiusX;
        double lastY = (-y - centerLocalY) / radiusY;
        double firstAngle = Math.Atan2(firstY, firstX);
        double sweep = Math.Atan2((firstX * lastY) - (firstY * lastX), (firstX * lastX) + (firstY * lastY));
        if (!segment.Sweep && sweep > 0) { sweep -= 2 * Math.PI; }
        if (segment.Sweep && sweep < 0) { sweep += 2 * Math.PI; }
        return new(centerX, centerY, radiusX, radiusY, cosine, sine, firstAngle, sweep);
    }

    internal DevicePoint At(double angle)
    {
        double x = RadiusX * Math.Cos(angle);
        double y = RadiusY * Math.Sin(angle);
        return new((Cosine * x) - (Sine * y) + CenterX, (Sine * x) + (Cosine * y) + CenterY);
    }
}
