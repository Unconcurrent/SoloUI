using System.Globalization;
using System.Runtime.CompilerServices;

namespace SoloUI.Controls;

/// <summary>The overall chart geometry.</summary>
public enum ChartPlotKind
{
    /// <summary>Series of line, area and scatter observations on common axes.</summary>
    Cartesian,
    /// <summary>Vertical bars grouped or stacked at each category.</summary>
    Columns,
    /// <summary>Horizontal bars grouped or stacked at each category.</summary>
    Bars,
    /// <summary>Sectors of a disk.</summary>
    Pie,
    /// <summary>Sectors of a ring.</summary>
    Doughnut,
}

/// <summary>How a bar plot places series at a shared category.</summary>
public enum ChartBarMode
{
    /// <summary>Places series side by side.</summary>
    Grouped,
    /// <summary>Stacks positive and negative series independently from zero.</summary>
    Stacked,
}

/// <summary>The stable identity of a chart point or slice.</summary>
/// <param name="SeriesKey">The owning series key, or null for a circular slice.</param>
/// <param name="PointKey">The point or slice key.</param>
public readonly record struct ChartPointKey(string? SeriesKey, string PointKey);

/// <summary>A validated snapshot that can be shared across independent chart controls.</summary>
public sealed partial class ChartPlot
{
    private const string _defaultIndexedLineLabel = "Samples";
    private readonly Dictionary<string, int> _seriesKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _sliceKeys = new(StringComparer.Ordinal);

    /// <summary>Gets an empty numerical Cartesian plot.</summary>
    public static ChartPlot Empty { get; } = Cartesian(ChartDomain.Numeric(), []);

    /// <summary>Creates one numeric line with a coordinate for each zero-based sample position.</summary>
    /// <param name="values">Finite values in enumeration order.</param>
    // Prefer the gap-aware route for target-typed collection literals, including [].
    [OverloadResolutionPriority(-1)]
    public static ChartPlot IndexedLine(IEnumerable<double> values) => IndexedLine(values, _defaultIndexedLineLabel);

    /// <summary>Creates one numeric line with a coordinate for each zero-based sample position.</summary>
    /// <param name="values">Finite values in enumeration order.</param>
    /// <param name="label">The series legend label.</param>
    [OverloadResolutionPriority(-1)]
    public static ChartPlot IndexedLine(IEnumerable<double> values, string label)
    {
        ArgumentNullException.ThrowIfNull(values);
        return IndexedLine(values.Select(static value => (double?)value), label);
    }

    /// <summary>Creates one numeric line with a coordinate for each zero-based sample position.</summary>
    /// <param name="values">Finite values or null gaps in enumeration order.</param>
    public static ChartPlot IndexedLine(IEnumerable<double?> values) => IndexedLine(values, _defaultIndexedLineLabel);

    /// <summary>Creates one numeric line with a coordinate for each zero-based sample position.</summary>
    /// <param name="values">Finite values or null gaps in enumeration order.</param>
    /// <param name="label">The series legend label.</param>
    /// <remarks>Point identity follows sample position. Use <see cref="Cartesian"/> for caller-defined observation keys.</remarks>
    public static ChartPlot IndexedLine(IEnumerable<double?> values, string label)
    {
        ArgumentNullException.ThrowIfNull(values);
        var points = values.Select(static (value, index) =>
            new ChartPoint(index.ToString(CultureInfo.InvariantCulture), new ChartCoordinate(index), value));
        return Cartesian(ChartDomain.Numeric(), [new("indexed-line", label, ChartSeriesKind.Line, points)]);
    }

    /// <summary>Creates a line, area or scatter plot on a common domain and value axis.</summary>
    public static ChartPlot Cartesian(ChartDomain domain, IEnumerable<ChartSeries> series, ChartScale valueScale = ChartScale.Linear)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(series);
        return new(ChartPlotKind.Cartesian, domain, [.. series], valueScale, ChartBarMode.Grouped);
    }

    /// <summary>Creates grouped or signed-stacked bars sharing a category order.</summary>
    public static ChartPlot BarChart(ChartDomain categories, IEnumerable<ChartSeries> series,
        ChartBarMode mode = ChartBarMode.Grouped, bool horizontal = false)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(series);
        return new(horizontal ? ChartPlotKind.Bars : ChartPlotKind.Columns, categories, [.. series], ChartScale.Linear, mode);
    }

    /// <summary>Creates a pie or doughnut from nonnegative weights in declaration order.</summary>
    public static ChartPlot Circular(IEnumerable<ChartSlice> slices, bool doughnut = false)
    {
        ArgumentNullException.ThrowIfNull(slices);
        return new(doughnut ? ChartPlotKind.Doughnut : ChartPlotKind.Pie, [.. slices]);
    }

    /// <summary>Gets the overall geometry.</summary>
    public ChartPlotKind Kind { get; }
    /// <summary>Gets the common Cartesian domain, or null for a circular plot.</summary>
    public ChartDomain? Domain { get; }
    /// <summary>Gets the Cartesian value scale. Circular plots use linear weights.</summary>
    public ChartScale ValueScale { get; }
    /// <summary>Gets the grouping mode for bar plots.</summary>
    public ChartBarMode BarMode { get; }
    /// <summary>Gets the series in drawing order.</summary>
    public IReadOnlyList<ChartSeries> Series { get; }
    /// <summary>Gets the circular slices in clockwise drawing order.</summary>
    public IReadOnlyList<ChartSlice> Slices { get; }

    internal ChartSeriesData[] Data { get; }
    internal bool IsBar => Kind is ChartPlotKind.Bars or ChartPlotKind.Columns;

    internal bool TrySample(ChartPointKey key, out int seriesIndex, out ChartSample sample)
    {
        sample = default;
        return key.SeriesKey is { } series && _seriesKeys.TryGetValue(series, out seriesIndex)
            ? Data[seriesIndex].TryPoint(key.PointKey, out sample) : MissingSeries(out seriesIndex);
    }

    internal bool TrySlice(string key, out int index) => _sliceKeys.TryGetValue(key, out index);
    internal bool ContainsSeries(string key) => _seriesKeys.ContainsKey(key);

    private static bool MissingSeries(out int seriesIndex)
    {
        seriesIndex = -1;
        return false;
    }
}

internal readonly record struct ChartSample(ChartPoint Point, ChartPosition Position, int DeclaredAt);

internal sealed class ChartSeriesData(ChartSeries series, ChartSample[] samples, Dictionary<string, int> pointKeys)
{
    internal ChartSeries Series { get; } = series;
    internal ChartSample[] Samples { get; } = samples;

    internal bool TryPoint(string key, out ChartSample sample)
    {
        if (pointKeys.TryGetValue(key, out int index))
        {
            sample = Samples[index];
            return true;
        }
        sample = default;
        return false;
    }

    internal int LowerBound(ChartPosition position, bool afterEqual = false)
    {
        int lo = 0;
        int hi = Samples.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int order = Samples[mid].Position.CompareTo(position);
            if (order < 0 || afterEqual && order == 0) { lo = mid + 1; }
            else { hi = mid; }
        }
        return lo;
    }

    internal int LowerBound(ChartAxis axis, double fraction, bool afterEqual = false)
    {
        int lo = 0;
        int hi = Samples.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            double position = axis.Normalize(Samples[mid].Position);
            if (position < fraction || afterEqual && position == fraction) { lo = mid + 1; }
            else { hi = mid; }
        }
        return lo;
    }
}
