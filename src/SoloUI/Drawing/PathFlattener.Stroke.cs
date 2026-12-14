namespace SoloUI.Drawing;

internal sealed partial class PathFlattener
{
    private readonly List<DevicePoint> _vertices = [];
    private readonly List<StrokeFigure> _figures = [];
    private readonly List<byte> _strokeCorners = [];
    private PhysicalPoint _strokeOrigin;
    private bool _collectingStroke;
    private bool _strokeFigureActive;
    private bool _strokeFigureDrawn;
    private int _strokeFigureStart;

    internal void BuildStroke(DrawingPath path, PhysicalPoint origin, float scale, double physicalWidth, LineCap cap, LineJoin join,
        DeviceTransform? transform = null)
    {
        SetOutputTransform(transform);
        Edges.Clear();
        _vertices.Clear();
        _strokeCorners.Clear();
        _figures.Clear();
        _strokeFigureActive = false;
        _strokeOrigin = origin;
        _collectingStroke = true;
        try
        {
            CollectStroke(path, default, scale);
        }
        finally
        {
            _collectingStroke = false;
        }

        double half = physicalWidth / 2;
        foreach (StrokeFigure figure in _figures) { StrokeFigureEdges(figure, half, cap, join); }
        Edges.Sort(static (left, right) => left.Top.CompareTo(right.Top));
    }

    internal void BuildLine(DevicePoint start, DevicePoint end, PhysicalPoint origin, double width)
    {
        SetOutputTransform(null);
        Edges.Clear();
        _strokeOrigin = origin;
        if (start == end) { return; }
        DevicePoint direction = Direction(start, end);
        DevicePoint normal = new(-direction.Y * width / 2, direction.X * width / 2);
        AddQuad(Subtract(start, normal), Subtract(end, normal), Add(end, normal), Add(start, normal));
        Edges.Sort(static (left, right) => left.Top.CompareTo(right.Top));
    }

    private void CollectStroke(DrawingPath path, DevicePoint origin, double scale)
    {
        DevicePoint current = default;
        DevicePoint start = default;
        foreach (PathSegment segment in path.Segments)
        {
            DevicePoint first = Transform(segment.First, origin, scale, false);
            if (segment.Kind == PathSegmentKind.Move)
            {
                FinishStrokeFigure(closed: false);
                current = start = first;
                StartStrokeFigure(current);
                continue;
            }

            if (segment.Kind == PathSegmentKind.Close)
            {
                if (_strokeFigureActive)
                {
                    _strokeFigureDrawn = true;
                    AddLine(current, start);
                    FinishStrokeFigure(closed: true);
                }

                current = start;
                continue;
            }

            if (segment.Kind == PathSegmentKind.Arc && current == first) { continue; }
            if (!_strokeFigureActive) { StartStrokeFigure(current); }
            _strokeFigureDrawn = true;
            switch (segment.Kind)
            {
                case PathSegmentKind.Line:
                    AddLine(current, first);
                    current = first;
                    break;
                case PathSegmentKind.Quadratic:
                    DevicePoint quadraticEnd = Transform(segment.Second, origin, scale, false);
                    AddQuadratic(current, first, quadraticEnd, 0);
                    current = quadraticEnd;
                    break;
                case PathSegmentKind.Cubic:
                    DevicePoint cubicEnd = Transform(segment.Third, origin, scale, false);
                    AddCubic(current, first, Transform(segment.Second, origin, scale, false), cubicEnd, 0);
                    current = cubicEnd;
                    break;
                case PathSegmentKind.Arc:
                    AddArc(current, first, segment, scale);
                    current = first;
                    break;
            }

            _strokeCorners[^1] = 1;
        }

        FinishStrokeFigure(closed: false);
    }

    private void StartStrokeFigure(DevicePoint point)
    {
        _strokeFigureStart = _vertices.Count;
        _vertices.Add(point);
        _strokeCorners.Add(1);
        _strokeFigureActive = true;
        _strokeFigureDrawn = false;
    }

    private void FinishStrokeFigure(bool closed)
    {
        if (!_strokeFigureActive) { return; }
        int count = _vertices.Count - _strokeFigureStart;
        if (!_strokeFigureDrawn)
        {
            _vertices.RemoveRange(_strokeFigureStart, count);
            _strokeCorners.RemoveRange(_strokeFigureStart, count);
        }
        else
        {
            if (closed && count > 1 && _vertices[^1] == _vertices[_strokeFigureStart])
            {
                _vertices.RemoveAt(_vertices.Count - 1);
                _strokeCorners.RemoveAt(_strokeCorners.Count - 1);
                count--;
            }

            _figures.Add(new(_strokeFigureStart, count, closed));
        }

        _strokeFigureActive = false;
    }

    private void StrokeFigureEdges(StrokeFigure figure, double half, LineCap cap, LineJoin join)
    {
        DevicePoint first = _vertices[figure.Start];
        if (figure.Count == 1)
        {
            if (cap == LineCap.Round) { AddSector(first, half, 0, 2 * Math.PI); }
            else if (cap == LineCap.Square)
            {
                AddQuad(new(first.X - half, first.Y - half), new(first.X + half, first.Y - half),
                    new(first.X + half, first.Y + half), new(first.X - half, first.Y + half));
            }

            return;
        }

        int segments = figure.Closed ? figure.Count : figure.Count - 1;
        for (int index = 0; index < segments; index++)
        {
            DevicePoint a = _vertices[figure.Start + index];
            DevicePoint b = _vertices[figure.Start + ((index + 1) % figure.Count)];
            DevicePoint direction = Direction(a, b);
            DevicePoint normal = new(-direction.Y * half, direction.X * half);
            AddQuad(Subtract(a, normal), Subtract(b, normal), Add(b, normal), Add(a, normal));
        }

        for (int index = figure.Closed ? 0 : 1; index < segments; index++)
        {
            DevicePoint previous = _vertices[figure.Start + ((index + figure.Count - 1) % figure.Count)];
            DevicePoint vertex = _vertices[figure.Start + index];
            DevicePoint next = _vertices[figure.Start + ((index + 1) % figure.Count)];
            LineJoin corner = _strokeCorners[figure.Start + index] != 0 ? join : LineJoin.Round;
            AddJoin(vertex, Direction(previous, vertex), Direction(vertex, next), half, corner);
        }

        if (!figure.Closed)
        {
            DevicePoint last = _vertices[figure.Start + figure.Count - 1];
            AddCap(first, Direction(first, _vertices[figure.Start + 1]), half, cap, starting: true);
            AddCap(last, Direction(_vertices[figure.Start + figure.Count - 2], last), half, cap, starting: false);
        }
    }

    private void AddJoin(DevicePoint vertex, DevicePoint incoming, DevicePoint outgoing, double half, LineJoin join)
    {
        double cross = Cross(incoming, outgoing);
        double dot = Math.Clamp((incoming.X * outgoing.X) + (incoming.Y * outgoing.Y), -1, 1);
        if (cross == 0 && dot >= 0) { return; }
        double turn = Math.Atan2(cross, dot);
        double side = turn >= 0 ? -1 : 1;
        DevicePoint a = new(vertex.X - (incoming.Y * half * side), vertex.Y + (incoming.X * half * side));
        DevicePoint b = new(vertex.X - (outgoing.Y * half * side), vertex.Y + (outgoing.X * half * side));
        if (join == LineJoin.Round)
        {
            AddSector(vertex, half, Math.Atan2(a.Y - vertex.Y, a.X - vertex.X), turn);
            return;
        }

        // Reject the over-limit angle before intersection, avoiding unstable division near a reversal.
        if (join == LineJoin.Miter && (1 + dot) >= 1d / 8 && cross != 0)
        {
            double distance = Cross(Subtract(b, a), outgoing) / cross;
            DevicePoint tip = new(a.X + (incoming.X * distance), a.Y + (incoming.Y * distance));
            AddQuad(vertex, a, tip, b);
        }
        else { AddTriangle(vertex, a, b); }
    }

    private void AddCap(DevicePoint vertex, DevicePoint direction, double half, LineCap cap, bool starting)
    {
        if (cap == LineCap.Butt) { return; }
        DevicePoint normal = new(-direction.Y * half, direction.X * half);
        if (cap == LineCap.Round)
        {
            DevicePoint edge = starting ? normal : new(-normal.X, -normal.Y);
            AddSector(vertex, half, Math.Atan2(edge.Y, edge.X), Math.PI);
            return;
        }

        double sign = starting ? -1 : 1;
        DevicePoint end = new(vertex.X + (direction.X * half * sign), vertex.Y + (direction.Y * half * sign));
        AddQuad(Subtract(vertex, normal), Subtract(end, normal), Add(end, normal), Add(vertex, normal));
    }

    private void AddSector(DevicePoint center, double radius, double start, double sweep)
    {
        if (sweep < 0) { start += sweep; sweep = -sweep; }
        double step = 2 * Math.Acos(Math.Clamp(1 - (_tolerance / radius), -1, 1));
        int count = step == 0 ? 65536 : (int)Math.Clamp(Math.Ceiling(sweep / step), 1, 65536);
        DevicePoint first = new(center.X + (radius * Math.Cos(start)), center.Y + (radius * Math.Sin(start)));
        AddStrokeEdge(center, first);
        DevicePoint previous = first;
        for (int index = 1; index <= count; index++)
        {
            double angle = start + (sweep * index / count);
            DevicePoint next = new(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));
            AddStrokeEdge(previous, next);
            previous = next;
        }

        AddStrokeEdge(previous, center);
    }

    private void AddTriangle(DevicePoint a, DevicePoint b, DevicePoint c)
    {
        if (Cross(Subtract(b, a), Subtract(c, a)) < 0) { (b, c) = (c, b); }
        AddStrokeEdge(a, b);
        AddStrokeEdge(b, c);
        AddStrokeEdge(c, a);
    }

    private void AddQuad(DevicePoint a, DevicePoint b, DevicePoint c, DevicePoint d)
    {
        double area = Cross(Subtract(b, a), Subtract(c, a)) + Cross(Subtract(c, a), Subtract(d, a));
        if (area < 0) { (b, d) = (d, b); }
        AddStrokeEdge(a, b);
        AddStrokeEdge(b, c);
        AddStrokeEdge(c, d);
        AddStrokeEdge(d, a);
    }

    // Expand in local physical coordinates first, so a huge centre and half-width can cancel before translation.
    private void AddStrokeEdge(DevicePoint start, DevicePoint end) =>
        AddLine(_strokeOrigin.Add(start), _strokeOrigin.Add(end));

    private static DevicePoint Direction(DevicePoint start, DevicePoint end)
    {
        double x = end.X - start.X;
        double y = end.Y - start.Y;
        double length = Math.Sqrt((x * x) + (y * y));
        return new(x / length, y / length);
    }

    private static DevicePoint Add(DevicePoint a, DevicePoint b) => new(a.X + b.X, a.Y + b.Y);
    private static DevicePoint Subtract(DevicePoint a, DevicePoint b) => new(a.X - b.X, a.Y - b.Y);
    private static double Cross(DevicePoint a, DevicePoint b) => (a.X * b.Y) - (a.Y * b.X);
    private readonly record struct StrokeFigure(int Start, int Count, bool Closed);
}
