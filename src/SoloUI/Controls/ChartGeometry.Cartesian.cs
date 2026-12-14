using System.Drawing;

namespace SoloUI.Controls;

internal sealed partial class ChartGeometry
{
    private double FirstBar => _projection.FirstDomain.Number - 0.4;
    private double LastBar => _projection.LastDomain.Number + 0.4;

    private void PrepareBars(ChartSeriesData series, Layer layer, bool stacked, int group, int visible)
    {
        int end = series.LowerBound(new(LastBar), afterEqual: true);
        for (int index = series.LowerBound(new(FirstBar)); index < end; index++)
        {
            var sample = series.Samples[index];
            if (sample.Point.Value is not { } value) { continue; }
            if (value == 0)
            {
                // A category with an observed zero still has data, but no mark to hit or paint.
                HasData = true;
                continue;
            }
            var position = sample.Position.Number;
            double breadth = stacked ? 0.8 : 0.8 / visible;
            double low = position - 0.4 + (stacked ? 0 : group * breadth);
            (double start, double finish) = stacked ? AddStack((int)position, value) : (0, value);
            var a = _projection.Point(new(low), start);
            var b = _projection.Point(new(low + breadth), finish);
            var bounds = Snap(RectangleF.Intersect(Bounds, Between(a, b)), _scale);
            if (bounds.Width <= 0 || bounds.Height <= 0) { continue; }
            var anchor = new PointF(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2));
            var data = new ChartMark(new(series.Series.Key, sample.Point.Key), layer.Index, index,
                sample.Position, anchor, bounds, value)
            {
                BarColor = sample.Point.BarColor,
            };
            int mark = AddMark(data);
            layer.Marks.Add(mark);
            _hits.AddBar(in bounds, mark);
            HasData = true;
        }
    }

    private void PrepareSeries(ChartSeriesData series, Layer layer)
    {
        var source = series.Series;
        layer.Style = source.Style;
        layer.Marker = ResolveMarker(source.Kind, source.Style.Marker, layer.Index);
        bool connected = source.Kind != ChartSeriesKind.Scatter;
        bool area = source.Kind == ChartSeriesKind.Area && source.Style.AreaOpacity > 0;
        var stroke = ResolveStroke(source.Style.Stroke, layer.Index);
        float extent = Math.Max(Bounds.Width, Bounds.Height);
        layer.StrokeWidth = Math.Min(source.Style.StrokeWidth, extent);
        layer.MarkerRadius = layer.Marker == ChartMarker.None ? 0 : Math.Min(source.Style.MarkerSize / 2, extent);
        double viewportSpan = _projection.Viewport.DomainEnd - _projection.Viewport.DomainStart;
        float reach = Math.Max(layer.MarkerRadius, connected ? layer.StrokeWidth / 2 : 0);
        double margin = viewportSpan * (reach / (double)Bounds.Width);
        int begin = series.LowerBound(_projection.Domain, _projection.Viewport.DomainStart - margin);
        int end = series.LowerBound(_projection.Domain, _projection.Viewport.DomainEnd + margin, afterEqual: true);
        if (connected)
        {
            begin = Math.Max(0, begin - 1);
            end = Math.Min(series.Samples.Length, end + 1);
        }

        PointF previous = default;
        PointF baseline = default;
        int previousMark = -1;
        int runLength = 0;
        double phase = 0;
        for (int index = begin; index < end; index++)
        {
            var sample = series.Samples[index];
            if (sample.Point.Value is not { } value)
            {
                CloseArea(layer, baseline, area, runLength);
                runLength = 0;
                phase = 0;
                continue;
            }

            PointF point = _projection.Point(sample.Position, value);
            int mark = AddVisiblePoint(layer, source, sample, point, index, value);
            if (!connected) { continue; }
            if (area) { ExtendArea(layer, sample.Position, previous, point, source.Baseline, runLength, out baseline); }
            if (runLength > 0) { AddStrokeSegment(layer, previous, point, previousMark, mark, stroke, ref phase); }
            previous = point;
            previousMark = mark;
            runLength++;
        }
        CloseArea(layer, baseline, area, runLength);

        foreach (int mark in layer.Marks)
        {
            _hits.AddMarker(_points[mark].Anchor, layer.MarkerRadius, layer.Marker, mark);
        }
    }

    private int AddVisiblePoint(Layer layer, ChartSeries series, ChartSample sample, PointF point, int order,
        double value)
    {
        var footprint = RectangleF.Intersect(Bounds, Centered(point, layer.MarkerRadius));
        bool visibleMarker = ChartMarkShape.Intersects(Bounds, in footprint, in point, layer.MarkerRadius, layer.Marker);
        if (!visibleMarker && !_projection.Contains(point)) { return -1; }
        HasData |= visibleMarker;
        int mark = AddMark(new(new(series.Key, sample.Point.Key), layer.Index,
            order, sample.Position, point, visibleMarker ? footprint : RectangleF.Empty, value, visibleMarker));
        if (visibleMarker) { layer.Marks.Add(mark); }
        return mark;
    }

    private void ExtendArea(Layer layer, ChartPosition position, PointF previous, PointF point,
        double value, int runLength, out PointF baseline)
    {
        baseline = _projection.Point(position, value);
        if (runLength == 0) { layer.Area.MoveTo(baseline); }
        else if (AreaEntersPlot(previous, point, baseline.Y))
        {
            layer.HasArea = true;
            HasData = true;
        }
        layer.Area.LineTo(point);
    }

    private bool AreaEntersPlot(PointF first, PointF last, float baseline)
    {
        float left = Math.Max(Bounds.Left, Math.Min(first.X, last.X));
        float right = Math.Min(Bounds.Right, Math.Max(first.X, last.X));
        if (left >= right) { return false; }
        double dx = (double)last.X - first.X;
        double slope = (last.Y - (double)first.Y) / dx;
        double low = first.Y + ((left - first.X) * slope);
        double high = first.Y + ((right - first.X) * slope);
        return Math.Min(baseline, Math.Min(low, high)) < Bounds.Bottom &&
            Math.Max(baseline, Math.Max(low, high)) > Bounds.Top;
    }

    private static void CloseArea(Layer layer, PointF baseline, bool area, int runLength)
    {
        if (!area || runLength == 0) { return; }
        layer.Area.LineTo(baseline);
        layer.Area.Close();
    }

    private void AddStrokeSegment(Layer layer, PointF first, PointF last, int earlier, int later, ChartStroke stroke, ref double phase)
    {
        PointF origin = first;
        double length = Distance(first, last);
        double ink = stroke == ChartStroke.Dotted ? 2 : 7;
        double period = ink + 4;
        double previousPhase = phase;
        phase = (phase + length) % period;
        float radius = layer.StrokeWidth / 2;
        if (!ChartHitGrid.Clip(RectangleF.Inflate(Bounds, radius, radius), ref first, ref last)) { return; }
        if (stroke == ChartStroke.Solid)
        {
            AddStrokePiece(layer, first, last, radius, earlier, later);
            return;
        }

        double dx = (double)last.X - first.X;
        double dy = (double)last.Y - first.Y;
        double visibleLength = Distance(first, last);
        double firstInk = -((previousPhase + Distance(origin, first)) % period);
        if (firstInk + ink <= 0) { firstInk += period; }
        for (double start = firstInk; start < visibleLength; start += period)
        {
            var a = Interpolate(first, dx, dy, Math.Max(0, start / visibleLength));
            var b = Interpolate(first, dx, dy, Math.Min(1, (start + ink) / visibleLength));
            AddStrokePiece(layer, a, b, radius, earlier, later);
        }
    }

    private void AddStrokePiece(Layer layer, PointF first, PointF last, float radius, int earlier, int later)
    {
        if (!ChartMarkShape.StrokeIntersects(Bounds, in first, in last, radius)) { return; }
        layer.Stroke.MoveTo(first);
        layer.Stroke.LineTo(last);
        layer.HasStroke = true;
        HasData = true;
        MarkStrokeEndpoint(earlier, later, first, last, radius * 2);
        MarkStrokeEndpoint(later, earlier, first, last, radius * 2);
        _hits.AddSegment(in first, in last, radius, earlier, later);
    }

    private static double Distance(PointF first, PointF last)
    {
        double x = (double)last.X - first.X;
        double y = (double)last.Y - first.Y;
        return Math.Sqrt((x * x) + (y * y));
    }

    private static PointF Interpolate(PointF first, double dx, double dy, double value) =>
        new((float)(first.X + (dx * value)), (float)(first.Y + (dy * value)));

    private static RectangleF Between(PointF first, PointF last) => RectangleF.FromLTRB(
        Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Max(first.X, last.X), Math.Max(first.Y, last.Y));

    internal static RectangleF Snap(RectangleF bounds, float scale) => RectangleF.FromLTRB(
        SnapEdge(bounds.Left, scale), SnapEdge(bounds.Top, scale), SnapEdge(bounds.Right, scale), SnapEdge(bounds.Bottom, scale));

    private static float SnapEdge(float value, float scale) =>
        LayoutRounding.LogicalEdge(LayoutRounding.PhysicalEdge(value, scale), scale);

    internal static RectangleF Centered(PointF point, float radius) =>
        new(point.X - radius, point.Y - radius, radius * 2, radius * 2);

    private static ChartStroke ResolveStroke(ChartStroke stroke, int series) => stroke != ChartStroke.Automatic
        ? stroke : (ChartStroke)(1 + (series % 3));

    private static ChartMarker ResolveMarker(ChartSeriesKind kind, ChartMarker marker, int series)
    {
        if (marker != ChartMarker.Automatic) { return marker; }
        return kind == ChartSeriesKind.Area ? ChartMarker.None : (ChartMarker)(2 + (series % 4));
    }
}
