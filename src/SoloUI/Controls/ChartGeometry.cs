using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class ChartGeometry
{
    private readonly List<Layer> _layers = [];
    private readonly List<ChartMark> _points = [];
    private readonly ChartHitGrid _hits = new();
    private readonly Dictionary<ChartPointKey, int> _pointIndexes = [];
    private readonly List<int> _navigation = [];
    private readonly Comparison<int> _compareNavigation;
    private (double Positive, double Negative)[] _stacks = [];
    private int _firstStack;
    private ChartProjection _projection;
    private ChartPlot _plot = ChartPlot.Empty;
    private int _layerCount;
    private double _circleStart;
    private float _scale;
    private PointF _center;
    private float _outer;
    private float _inner;

    internal RectangleF Bounds { get; private set; }
    internal ChartProjection Projection => _projection;
    internal bool HasData { get; private set; }
    internal int NavigableCount => _navigation.Count;

    internal ChartGeometry() => _compareNavigation = CompareNavigation;

    internal ChartMark Navigate(int index) => _points[_navigation[index]];

    internal int NavigationIndex(ChartPointKey key)
    {
        if (!_pointIndexes.TryGetValue(key, out int point)) { return -1; }
        int first = 0;
        int last = _navigation.Count - 1;
        while (first <= last)
        {
            int middle = first + ((last - first) / 2);
            int order = CompareNavigation(_navigation[middle], point);
            if (order == 0) { return middle; }
            if (order < 0) { first = middle + 1; }
            else { last = middle - 1; }
        }
        return -1;
    }

    internal ChartMark? Hit(PointF position)
    {
        if (!Bounds.Contains(position)) { return null; }
        int index = _plot.Domain is null ? CircularHit(position) : _hits.Find(in position, _points);
        return index >= 0 ? _points[index] : null;
    }

    internal bool TryMark(ChartPointKey key, out ChartMark mark)
    {
        if (_pointIndexes.TryGetValue(key, out int index) && _points[index].Visible)
        {
            mark = _points[index];
            return true;
        }
        mark = default;
        return false;
    }

    internal void Prepare(ChartPlot plot, ChartOptions options, ChartViewport viewport, RectangleF bounds,
        HashSet<string> hidden, bool extentChanged, float scale = 1, ChartProjection? projection = null)
    {
        _plot = plot;
        Bounds = bounds;
        _scale = scale;
        _points.Clear();
        _pointIndexes.Clear();
        _navigation.Clear();
        _layerCount = 0;
        HasData = false;
        _hits.Reset(in bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        if (plot.Domain is { } domain)
        {
            var axes = projection ?? ResolveProjection(plot, domain, options, hidden, extentChanged);
            _projection = axes with { Bounds = bounds, Viewport = viewport };
            PrepareCartesian(domain, hidden);
        }
        else { PrepareCircular(options, hidden); }

        for (int index = 0; index < _points.Count; index++)
        {
            if (_points[index].Visible) { _navigation.Add(index); }
        }
        if (plot.Domain is not null) { _navigation.Sort(_compareNavigation); }
    }

    private int CompareNavigation(int a, int b)
    {
        var first = _points[a];
        var second = _points[b];
        int order = first.Position.CompareTo(second.Position);
        if (order != 0) { return order; }
        order = first.Series.CompareTo(second.Series);
        return order != 0 ? order : first.Order.CompareTo(second.Order);
    }

    internal ChartProjection ResolveProjection(ChartPlot plot, ChartDomain domain, ChartOptions options,
        HashSet<string> hidden, bool extentChanged) => extentChanged || _projection.Bounds.IsEmpty
            ? PrepareExtents(plot, domain, options, hidden) : _projection;

    private void PrepareCartesian(ChartDomain domain, HashSet<string> hidden)
    {
        bool stacked = _plot.IsBar && _plot.BarMode == ChartBarMode.Stacked;
        if (stacked)
        {
            int first = Math.Max(0, (int)Math.Ceiling(FirstBar));
            int last = Math.Min(domain.Categories.Count - 1, (int)Math.Floor(LastBar));
            ResetStacks(first, Math.Max(0, last - first + 1));
        }
        int visible = 0;
        foreach (var series in _plot.Data) { if (!hidden.Contains(series.Series.Key)) { visible++; } }

        int group = 0;
        for (int index = 0; index < _plot.Data.Length; index++)
        {
            var series = _plot.Data[index];
            if (hidden.Contains(series.Series.Key)) { continue; }
            var layer = BeginLayer(index, series.Series.Style.Color);
            if (_plot.IsBar) { PrepareBars(series, layer, stacked, group, visible); }
            else { PrepareSeries(series, layer); }
            group++;
        }
    }

    private ChartProjection PrepareExtents(ChartPlot plot, ChartDomain domain, ChartOptions options, HashSet<string> hidden)
    {
        bool stacked = plot.IsBar && plot.BarMode == ChartBarMode.Stacked;
        ChartExtent positions = default;
        ChartExtent values = default;
        if (stacked) { ResetStacks(0, domain.Categories.Count); }
        foreach (var series in plot.Data)
        {
            if (hidden.Contains(series.Series.Key)) { continue; }
            if (series.Series.Kind == ChartSeriesKind.Area) { values.Include(new(series.Series.Baseline)); }
            foreach (var sample in series.Samples)
            {
                positions.Include(sample.Position);
                if (sample.Point.Value is not { } value) { continue; }
                if (stacked) { value = AddStack((int)sample.Position.Number, value).End; }
                values.Include(new(value));
            }
        }

        if (plot.IsBar) { values.Include(new(0d)); }
        var (first, last) = positions.Resolve(domain.Kind, domain.Scale);
        var (low, high) = values.Resolve(ChartDomainKind.Numeric, plot.ValueScale);
        if (options.ValueAxis.Range is { } range)
        {
            low = new(range.Minimum.Number.GetValueOrDefault());
            high = new(range.Maximum.Number.GetValueOrDefault());
        }
        return new(default, ChartAxis.Create(domain, options.DomainAxis, first, last),
            ChartAxis.Create(ChartDomainKind.Numeric, plot.ValueScale, options.ValueAxis, low, high),
            ChartViewport.Full, plot.Kind == ChartPlotKind.Bars);
    }

    private Layer BeginLayer(int index, Color color)
    {
        if (_layerCount == _layers.Count) { _layers.Add(new()); }
        var layer = _layers[_layerCount++];
        layer.Reset(index, color);
        return layer;
    }

    private void ResetStacks(int first, int count)
    {
        _firstStack = first;
        if (_stacks.Length < count) { _stacks = new (double, double)[count]; }
        else { Array.Clear(_stacks, 0, count); }
    }

    private (double Start, double End) AddStack(int category, double value)
    {
        ref var stack = ref _stacks[category - _firstStack];
        ref double total = ref (value < 0 ? ref stack.Negative : ref stack.Positive);
        double start = total;
        total += value;
        return (start, total);
    }

    private int AddMark(ChartMark mark)
    {
        int index = _points.Count;
        _points.Add(mark);
        _pointIndexes.Add(mark.Key, index);
        return index;
    }

    private sealed class Layer
    {
        internal readonly DrawingPath Area = new();
        internal readonly DrawingPath Stroke = new();
        internal readonly DrawingPath Sector = new();
        internal readonly List<int> Marks = [];
        internal Color Color;
        internal Color PaintColor;
        internal Color AreaPaintColor;
        internal int Index;
        internal int SectorMark;
        internal ChartSeriesStyle? Style;
        internal ChartMarker Marker;
        internal float StrokeWidth;
        internal float MarkerRadius;
        internal bool HasArea;
        internal bool HasStroke;
        internal double AngleStart;
        internal double AngleEnd;
        internal double Proportion;
        internal PointF LabelPoint;

        internal void Reset(int index, Color color)
        {
            Area.Clear();
            Stroke.Clear();
            Sector.Clear();
            Marks.Clear();
            Index = index;
            Color = color;
            Style = null;
            HasArea = false;
            HasStroke = false;
            SectorMark = -1;
        }
    }
}

internal readonly record struct ChartMark(ChartPointKey Key, int Series, int Order, ChartPosition Position,
    PointF Anchor, RectangleF Bounds, double Value, bool Visible = true, ChartStrokeCue Stroke = default)
{
    internal Color BarColor { get; init; }
}
