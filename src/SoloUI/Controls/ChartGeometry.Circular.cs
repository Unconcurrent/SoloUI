using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class ChartGeometry
{
    private void PrepareCircular(ChartOptions options, HashSet<string> hidden)
    {
        double maximum = 0;
        for (int index = 0; index < _plot.Slices.Count; index++)
        {
            var slice = _plot.Slices[index];
            if (!hidden.Contains(slice.Key)) { maximum = Math.Max(maximum, slice.Value); }
        }
        if (maximum == 0) { return; }

        double total = 0;
        int last = 0;
        for (int index = 0; index < _plot.Slices.Count; index++)
        {
            var slice = _plot.Slices[index];
            double weight = slice.Value / maximum;
            if (weight <= 0 || hidden.Contains(slice.Key)) { continue; }
            total += weight;
            last = index;
        }

        _center = new(Bounds.Left + (Bounds.Width / 2), Bounds.Top + (Bounds.Height / 2));
        _outer = Math.Min(Bounds.Width, Bounds.Height) / 2;
        _inner = _plot.Kind == ChartPlotKind.Doughnut ? _outer * options.InnerRadius : 0;
        _circleStart = (options.StartAngle % 360) * (Math.PI / 180);
        double start = 0;
        for (int index = 0; index <= last; index++)
        {
            var slice = _plot.Slices[index];
            double proportion = (slice.Value / maximum) / total;
            if (proportion <= 0 || hidden.Contains(slice.Key)) { continue; }
            double end = index == last ? Math.Tau : Math.Min(Math.Tau, start + (proportion * Math.Tau));
            if (end <= start) { continue; }
            var layer = BeginLayer(index, slice.Color);
            layer.AngleStart = start;
            layer.AngleEnd = end;
            layer.Proportion = proportion;
            layer.LabelPoint = OnCircle((_outer + _inner) / 2, start + ((end - start) / 2));
            BuildSector(layer.Sector, start, end);
            layer.SectorMark = AddMark(new(new(null, slice.Key), index, index, new(index),
                layer.LabelPoint, Centered(layer.LabelPoint, 4), slice.Value));
            start = end;
        }
        HasData = _layerCount > 0;
    }

    private void BuildSector(DrawingPath path, double start, double end)
    {
        path.MoveTo(OnCircle(_outer, start));
        Arc(path, _outer, start, end);
        if (_inner > 0)
        {
            path.LineTo(OnCircle(_inner, end));
            Arc(path, _inner, end, start);
        }
        else { path.LineTo(_center); }
        path.Close();
    }

    private void Arc(DrawingPath path, float radius, double start, double end)
    {
        int pieces = (int)Math.Ceiling(Math.Abs(end - start) / (Math.PI / 2));
        for (int index = 1; index <= pieces; index++)
        {
            double angle = start + ((end - start) * index / pieces);
            path.ArcTo(new(radius, radius), 0, false, end > start, OnCircle(radius, angle));
        }
    }

    private PointF OnCircle(float radius, double angle)
    {
        var (sine, cosine) = Math.SinCos(_circleStart + angle);
        return new(_center.X + (radius * (float)sine), _center.Y - (radius * (float)cosine));
    }

    private int CircularHit(PointF point)
    {
        if (_layerCount == 0) { return -1; }
        double x = (double)point.X - _center.X;
        double y = (double)point.Y - _center.Y;
        double square = (x * x) + (y * y);
        if (square < (double)_inner * _inner || square > (double)_outer * _outer) { return -1; }
        if (square == 0) { return _layers[_layerCount - 1].SectorMark; }

        double angle = (Math.Atan2(x, -y) - _circleStart) % Math.Tau;
        if (angle < 0) { angle += Math.Tau; }
        if (angle == 0) { return _layers[_layerCount - 1].SectorMark; }
        int first = 0;
        int last = _layerCount - 1;
        while (first < last)
        {
            int middle = first + ((last - first) / 2);
            if (angle < _layers[middle].AngleEnd) { last = middle; }
            else { first = middle + 1; }
        }
        return _layers[first].SectorMark;
    }
}
