using System.Drawing;

namespace SoloUI.Drawing;

internal sealed partial class PathFlattener
{
    private const double _defaultTolerance = 1d / 64;
    private double _tolerance = _defaultTolerance;
    private double _toleranceSquared = _defaultTolerance * _defaultTolerance;
    private DeviceTransform? _outputTransform;
    internal List<PathEdge> Edges { get; } = [];

    internal void Build(DrawingPath path, PhysicalPoint origin, float scale)
        => Build(path, default, scale, false, physicalOrigin: origin);

    internal void Build(DrawingPath path, DevicePoint origin, double scale, bool invertY, DeviceTransform? transform = null,
        PhysicalPoint physicalOrigin = default)
    {
        SetOutputTransform(transform);
        Edges.Clear();
        DevicePoint current = default;
        DevicePoint start = default;
        bool hasFigure = false;
        foreach (PathSegment segment in path.Segments)
        {
            DevicePoint first = Place(segment.First);
            switch (segment.Kind)
            {
                case PathSegmentKind.Move:
                    if (hasFigure) { AddLine(current, start); }
                    current = start = first;
                    hasFigure = true;
                    break;
                case PathSegmentKind.Line:
                    AddLine(current, first);
                    current = first;
                    break;
                case PathSegmentKind.Quadratic:
                    DevicePoint quadraticEnd = Place(segment.Second);
                    AddQuadratic(current, first, quadraticEnd, 0);
                    current = quadraticEnd;
                    break;
                case PathSegmentKind.Cubic:
                    DevicePoint cubicEnd = Place(segment.Third);
                    AddCubic(current, first, Place(segment.Second), cubicEnd, 0);
                    current = cubicEnd;
                    break;
                case PathSegmentKind.Arc:
                    PathSegment arc = invertY ? segment with { Rotation = -segment.Rotation, Sweep = !segment.Sweep } : segment;
                    AddArc(current, first, arc, scale);
                    current = first;
                    break;
                case PathSegmentKind.Close:
                    AddLine(current, start);
                    current = start;
                    break;
            }
        }

        if (hasFigure) { AddLine(current, start); }
        Edges.Sort(static (left, right) => left.Top.CompareTo(right.Top));

        DevicePoint Place(PointF point) => physicalOrigin.Add(Transform(point, origin, scale, invertY));
    }

    private void AddLine(DevicePoint start, DevicePoint end)
    {
        if (_collectingStroke)
        {
            if (_vertices[^1] != end)
            {
                _vertices.Add(end);
                _strokeCorners.Add(0);
            }
            return;
        }

        if (_outputTransform is { } transform)
        {
            start = transform.Apply(start);
            end = transform.Apply(end);
        }
        if (start.Y == end.Y) { return; }
        bool down = start.Y < end.Y;
        DevicePoint top = down ? start : end;
        DevicePoint bottom = down ? end : start;
        Edges.Add(new(top.Y, bottom.Y, top.X, (bottom.X - top.X) / (bottom.Y - top.Y), down ? 1 : -1));
    }

    private void AddQuadratic(DevicePoint start, DevicePoint control, DevicePoint end, int depth)
    {
        double dx = start.X - (2 * control.X) + end.X;
        double dy = start.Y - (2 * control.Y) + end.Y;
        bool preserveShape = _collectingStroke && depth < 2 && (start != control || control != end);
        if (depth == 16 || (!preserveShape && ((dx * dx) + (dy * dy)) <= 16 * _toleranceSquared))
        {
            AddLine(start, end);
            return;
        }

        DevicePoint left = Midpoint(start, control);
        DevicePoint right = Midpoint(control, end);
        DevicePoint middle = Midpoint(left, right);
        AddQuadratic(start, left, middle, depth + 1);
        AddQuadratic(middle, right, end, depth + 1);
    }

    private void AddCubic(DevicePoint start, DevicePoint first, DevicePoint second, DevicePoint end, int depth)
    {
        double firstX = (3 * first.X) - (2 * start.X) - end.X;
        double firstY = (3 * first.Y) - (2 * start.Y) - end.Y;
        double secondX = (3 * second.X) - (2 * end.X) - start.X;
        double secondY = (3 * second.Y) - (2 * end.Y) - start.Y;
        double dx = Math.Max(Math.Abs(firstX), Math.Abs(secondX));
        double dy = Math.Max(Math.Abs(firstY), Math.Abs(secondY));
        bool preserveShape = _collectingStroke && depth < 2 && (start != first || first != second || second != end);
        if (depth == 16 || (!preserveShape && ((dx * dx) + (dy * dy)) <= 16 * _toleranceSquared))
        {
            AddLine(start, end);
            return;
        }

        DevicePoint a = Midpoint(start, first);
        DevicePoint b = Midpoint(first, second);
        DevicePoint c = Midpoint(second, end);
        DevicePoint d = Midpoint(a, b);
        DevicePoint e = Midpoint(b, c);
        DevicePoint middle = Midpoint(d, e);
        AddCubic(start, a, d, middle, depth + 1);
        AddCubic(middle, e, c, end, depth + 1);
    }

    private void AddArc(DevicePoint start, DevicePoint end, PathSegment segment, double scale)
    {
        if (start == end) { return; }
        if (segment.Radii.Width == 0 || segment.Radii.Height == 0)
        {
            AddLine(start, end);
            return;
        }

        EllipticalArc arc = EllipticalArc.Create(start, end, segment, scale);
        AddArc(start, end, arc);
    }

    private void AddArc(DevicePoint start, DevicePoint end, EllipticalArc arc)
    {
        double radius = Math.Max(arc.RadiusX, arc.RadiusY);
        double step = 2 * Math.Acos(Math.Clamp(1 - (_tolerance / radius), -1, 1));
        int count = step == 0 ? 65536 : (int)Math.Clamp(Math.Ceiling(Math.Abs(arc.Sweep) / step), 1, 65536);
        DevicePoint previous = start;
        for (int i = 1; i <= count; i++)
        {
            DevicePoint next = i == count ? end : arc.At(arc.Start + (arc.Sweep * i / count));
            AddLine(previous, next);
            previous = next;
        }
    }

    private static DevicePoint Transform(PointF point, DevicePoint origin, double scale, bool invertY) =>
        new((point.X * scale) + origin.X, (point.Y * (invertY ? -scale : scale)) + origin.Y);

    private static DevicePoint Midpoint(DevicePoint left, DevicePoint right) =>
        new((left.X + right.X) / 2, (left.Y + right.Y) / 2);
}

internal readonly record struct DevicePoint(double X, double Y);
internal readonly record struct PathEdge(double Top, double Bottom, double X, double Slope, int Winding);
