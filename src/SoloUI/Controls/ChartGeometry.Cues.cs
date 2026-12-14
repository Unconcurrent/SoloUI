using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class ChartGeometry
{
    private readonly DrawingPath _statePath = new();

    private Layer MarkLayer(ChartMark mark)
    {
        int low = 0;
        int high = _layerCount - 1;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (_layers[middle].Index < mark.Series) { low = middle + 1; }
            else { high = middle; }
        }
        return _layers[low];
    }

    internal RectangleF MarkStateBounds(ChartMark mark)
    {
        var bounds = _plot.Domain is null ? Centered(_center, _outer)
            : mark.Stroke.Width > 0 ? RectangleF.Inflate(Between(mark.Stroke.First, mark.Stroke.Last),
                mark.Stroke.Width / 2, mark.Stroke.Width / 2)
            : mark.Bounds.IsEmpty ? Centered(mark.Anchor, 2) : mark.Bounds;
        return RectangleF.Intersect(Bounds, RectangleF.Inflate(bounds, 3, 3));
    }

    internal void PaintSelection(Canvas canvas, ChartMark mark)
    {
        var layer = MarkLayer(mark);
        var fill = ResolveMarkColor(mark, layer.PaintColor);
        int brightness = fill.R * 3 + fill.G * 6 + fill.B;
        var tint = Color.FromArgb(112, brightness < 1280 ? Color.White : Color.Black);
        if (layer.SectorMark >= 0) { canvas.FillPath(layer.Sector, tint); }
        else if (_plot.IsBar) { canvas.FillRectangle(mark.Bounds, tint); }
        else if (mark.Stroke is { Width: > 0 } stroke)
        {
            BuildStrokeStatePath(stroke);
            canvas.DrawPath(_statePath, tint, stroke.Width, LineCap.Butt);
        }
        else
        {
            var (marker, radius) = StateMarker(mark, layer);
            DrawMarker(canvas, marker, mark.Anchor, radius, tint, Color.Empty);
        }
    }

    internal void PaintMarkFocus(Canvas canvas, ChartMark mark)
    {
        var layer = MarkLayer(mark);
        if (layer.SectorMark >= 0) { PaintSectorFocus(canvas, layer); }
        else if (_plot.IsBar)
        {
            canvas.DrawRectangle(RectangleF.Inflate(mark.Bounds, 2, 2), Color.Black, 2);
            canvas.DrawRectangle(RectangleF.Inflate(mark.Bounds, 1, 1), Color.White);
        }
        else if (mark.Stroke is { Width: > 0 } stroke)
        {
            PaintStrokeFocus(canvas, stroke);
        }
        else
        {
            var (marker, radius) = StateMarker(mark, layer);
            DrawMarker(canvas, marker, mark.Anchor, radius + 2, Color.Transparent, Color.Black);
            DrawMarker(canvas, marker, mark.Anchor, radius + 1, Color.Transparent, Color.White);
        }
    }

    private static (ChartMarker Marker, float Radius) StateMarker(ChartMark mark, Layer layer) =>
        mark.Bounds.IsEmpty ? (ChartMarker.Circle, 2) : (layer.Marker, layer.MarkerRadius);

    private void PaintSectorFocus(Canvas canvas, Layer layer)
    {
        float width = Math.Min(3, (_outer - _inner) / 2);
        float radius = _outer - width;
        if (width <= 0 || radius <= 0) { return; }
        double trim = Math.Min((layer.AngleEnd - layer.AngleStart) / 4, width / radius);
        double start = layer.AngleStart;
        double end = layer.AngleEnd;
        bool closed = end - start >= Math.Tau;
        if (!closed)
        {
            start += trim;
            end -= trim;
        }
        _statePath.Clear();
        _statePath.MoveTo(OnCircle(radius, start));
        Arc(_statePath, radius, start, end);
        if (closed) { _statePath.Close(); }
        canvas.DrawPath(_statePath, Color.Black, width, LineCap.Butt, LineJoin.Round);
        canvas.DrawPath(_statePath, Color.White, width / 3, LineCap.Butt, LineJoin.Round);
    }

    private void PaintStrokeFocus(Canvas canvas, ChartStrokeCue stroke)
    {
        BuildStrokeStatePath(stroke);
        canvas.DrawPath(_statePath, Color.Black, 3, LineCap.Butt);
        canvas.DrawPath(_statePath, Color.White, 1, LineCap.Butt);
    }

    private void BuildStrokeStatePath(ChartStrokeCue stroke)
    {
        _statePath.Clear();
        _statePath.MoveTo(stroke.First);
        _statePath.LineTo(stroke.Last);
    }

    private void MarkStrokeEndpoint(int index, int other, PointF first, PointF last, float width)
    {
        if (index < 0) { return; }
        var mark = _points[index];
        if (!mark.Bounds.IsEmpty) { return; }
        if (!mark.Visible)
        {
            mark = mark with { Visible = true };
            _points[index] = mark;
        }
        if (other >= 0 && !ClipStrokeToSample(mark.Anchor, _points[other].Anchor, ref first, ref last)) { return; }
        if (first == last) { return; }
        double distance = ChartMarkShape.SegmentDistanceSquared(mark.Anchor, in first, in last);
        if (mark.Stroke.Width > 0 && distance >= mark.Stroke.DistanceSquared) { return; }

        var cue = LocalStrokeCue(mark.Anchor, first, last, width, distance);
        _points[index] = mark with { Stroke = cue };
    }

    // The perpendicular bisector assigns ink to the same nearer sample as a hit on the stroke.
    private static bool ClipStrokeToSample(PointF anchor, PointF other, ref PointF first, ref PointF last)
    {
        double dx = (double)other.X - anchor.X;
        double dy = (double)other.Y - anchor.Y;
        double midpoint = ((dx * dx) + (dy * dy)) / 2;
        double from = ((first.X - (double)anchor.X) * dx) + ((first.Y - (double)anchor.Y) * dy) - midpoint;
        double to = ((last.X - (double)anchor.X) * dx) + ((last.Y - (double)anchor.Y) * dy) - midpoint;
        if (from > 0 && to > 0) { return false; }
        if (from <= 0 && to <= 0) { return true; }
        var boundary = Interpolate(first, (double)last.X - first.X, (double)last.Y - first.Y, from / (from - to));
        if (from > 0) { first = boundary; }
        else { last = boundary; }
        return true;
    }

    private static ChartStrokeCue LocalStrokeCue(PointF anchor, PointF first, PointF last, float width, double distance)
    {
        double dx = (double)last.X - first.X;
        double dy = (double)last.Y - first.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) { return new(first, last, width, distance); }
        double near = (((anchor.X - (double)first.X) * dx) + ((anchor.Y - (double)first.Y) * dy)) / (length * length);
        near = Math.Clamp(near, 0, 1);
        double radius = Math.Max(8, width / 2) / length;
        return new(Interpolate(first, dx, dy, Math.Max(0, near - radius)),
            Interpolate(first, dx, dy, Math.Min(1, near + radius)), width, distance);
    }
}

internal readonly record struct ChartStrokeCue(PointF First, PointF Last, float Width, double DistanceSquared);
