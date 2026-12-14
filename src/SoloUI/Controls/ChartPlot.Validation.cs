namespace SoloUI.Controls;

public sealed partial class ChartPlot
{
    private ChartPlot(ChartPlotKind kind, ChartDomain domain, ChartSeries[] series, ChartScale valueScale, ChartBarMode mode)
    {
        if (!Enum.IsDefined(valueScale)) { throw new ArgumentOutOfRangeException(nameof(valueScale)); }
        if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
        Kind = kind;
        Domain = domain;
        ValueScale = valueScale;
        BarMode = mode;
        if (IsBar && domain.Kind != ChartDomainKind.Category)
        {
            throw new ArgumentException("Bars require an ordered category domain.", nameof(domain));
        }

        Series = Array.AsReadOnly(series);
        Slices = [];
        Data = new ChartSeriesData[series.Length];
        for (int index = 0; index < series.Length; index++)
        {
            var item = series[index];
            ArgumentNullException.ThrowIfNull(item);
            if (!_seriesKeys.TryAdd(item.Key, index))
            {
                throw new ArgumentException("Series keys must be unique.", nameof(series));
            }
            Data[index] = PrepareSeries(domain, item);
        }
        if (IsBar && mode == ChartBarMode.Stacked) { ValidateStacks(); }
    }

    private ChartPlot(ChartPlotKind kind, ChartSlice[] slices)
    {
        Kind = kind;
        Slices = Array.AsReadOnly(slices);
        Series = [];
        Data = [];
        for (int index = 0; index < slices.Length; index++)
        {
            var slice = slices[index];
            ArgumentException.ThrowIfNullOrEmpty(slice.Key);
            ArgumentNullException.ThrowIfNull(slice.Label);
            if (!_sliceKeys.TryAdd(slice.Key, index) || !double.IsFinite(slice.Value) || slice.Value < 0)
            {
                throw new ArgumentException("Slice keys must be unique and weights must be finite and nonnegative.", nameof(slices));
            }
        }
    }

    private ChartSeriesData PrepareSeries(ChartDomain domain, ChartSeries series)
    {
        if (!Enum.IsDefined(series.Kind) || IsBar != (series.Kind == ChartSeriesKind.Bar)
            || series.Kind == ChartSeriesKind.Scatter && domain.Kind == ChartDomainKind.Category)
        {
            throw new ArgumentException("The series form is incompatible with the plot.", nameof(series));
        }
        ValidateStyle(series);
        if (!double.IsFinite(series.Baseline) ||
            series.Kind == ChartSeriesKind.Area && ValueScale == ChartScale.Logarithmic && series.Baseline <= 0)
        {
            throw new ArgumentException("An area baseline must be finite and valid on the value axis.", nameof(series));
        }

        var points = series.Observations;
        var prepared = new ChartSample[points.Length];
        var keys = new Dictionary<string, int>(points.Length, StringComparer.Ordinal);
        for (int index = 0; index < points.Length; index++)
        {
            var point = points[index];
            ArgumentException.ThrowIfNullOrEmpty(point.Key);
            if (!keys.TryAdd(point.Key, index) || !domain.TryPosition(point.Coordinate, out var position)
                || point.Value is { } value && (!double.IsFinite(value) || ValueScale == ChartScale.Logarithmic && value <= 0))
            {
                throw new ArgumentException("Point keys, positions and values must be valid for the series.", nameof(series));
            }
            prepared[index] = new(point, position, index);
        }
        Array.Sort(prepared, static (first, second) =>
        {
            int compared = first.Position.CompareTo(second.Position);
            return compared == 0 ? first.DeclaredAt.CompareTo(second.DeclaredAt) : compared;
        });
        for (int index = 0; index < prepared.Length; index++)
        {
            if (IsBar && index > 0 && prepared[index - 1].Position == prepared[index].Position)
            {
                throw new ArgumentException("A bar series may declare each category only once.", nameof(series));
            }
            keys[prepared[index].Point.Key] = index;
        }
        return new(series, prepared, keys);
    }

    private static void ValidateStyle(ChartSeries series)
    {
        var style = series.Style;
        if (!Enum.IsDefined(style.Marker) || !Enum.IsDefined(style.Stroke)
            || series.Kind == ChartSeriesKind.Scatter && style.Marker == ChartMarker.None
            || !float.IsFinite(style.StrokeWidth) || style.StrokeWidth <= 0
            || !float.IsFinite(style.MarkerSize) || style.MarkerSize <= 0
            || !float.IsFinite(style.AreaOpacity) || style.AreaOpacity is < 0 or > 1)
        {
            throw new ArgumentException("Mark dimensions, styles and opacity must be valid.", nameof(series));
        }
    }

    private void ValidateStacks()
    {
        var totals = new (double Positive, double Negative)[Domain?.Categories.Count ?? 0];
        foreach (var series in Data)
        {
            foreach (var sample in series.Samples)
            {
                if (sample.Point.Value is not { } value) { continue; }
                ref var total = ref totals[(int)sample.Position.Number];
                if (value >= 0) { total.Positive += value; }
                else { total.Negative += value; }
                if (!double.IsFinite(total.Positive) || !double.IsFinite(total.Negative))
                {
                    throw new ArgumentException("A signed stack sum is outside the finite numerical range.");
                }
            }
        }
    }
}
