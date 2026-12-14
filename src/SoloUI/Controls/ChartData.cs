using System.Drawing;

namespace SoloUI.Controls;

/// <summary>The type of positions on a chart domain.</summary>
public enum ChartDomainKind
{
    /// <summary>Finite numerical positions.</summary>
    Numeric,
    /// <summary>Instants ordered by UTC time.</summary>
    Calendar,
    /// <summary>Keys ordered by the chart's category declarations.</summary>
    Category,
}

/// <summary>A linear or base-10 logarithmic chart axis.</summary>
public enum ChartScale
{
    /// <summary>Distances are proportional to the numerical differences.</summary>
    Linear,
    /// <summary>Distances are proportional to differences in the logarithms of positive values.</summary>
    Logarithmic,
}

/// <summary>A typed coordinate in a chart domain.</summary>
public readonly record struct ChartCoordinate
{
    /// <summary>Creates a finite numerical coordinate.</summary>
    public ChartCoordinate(double number)
    {
        if (!double.IsFinite(number)) { throw new ArgumentOutOfRangeException(nameof(number)); }
        _number = number;
    }

    /// <summary>Creates a calendar coordinate from an instant.</summary>
    public ChartCoordinate(DateTimeOffset instant)
    {
        Kind = ChartDomainKind.Calendar;
        Instant = instant;
    }

    /// <summary>Creates a coordinate selecting a declared category key.</summary>
    public ChartCoordinate(string categoryKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(categoryKey);
        Kind = ChartDomainKind.Category;
        CategoryKey = categoryKey;
    }

    /// <summary>Gets the type of coordinate. The default is numerical zero.</summary>
    public ChartDomainKind Kind { get; }
    /// <summary>Gets the numerical coordinate, or null for a different domain type.</summary>
    public double? Number => Kind == ChartDomainKind.Numeric ? _number : null;
    /// <summary>Gets the calendar instant, or null for a different domain type.</summary>
    public DateTimeOffset? Instant { get; }
    /// <summary>Gets the category key, or null for a different domain type.</summary>
    public string? CategoryKey { get; }

    private readonly double _number;
}

/// <summary>A declared category. Labels may repeat and keys must be unique within the domain.</summary>
/// <param name="Key">The stable category key.</param>
/// <param name="Label">The displayed label.</param>
public readonly record struct ChartCategory(string Key, string Label);

/// <summary>A Cartesian observation. A missing value is an explicit gap.</summary>
/// <param name="Key">The stable point key within the series.</param>
/// <param name="Coordinate">The position on the shared domain.</param>
/// <param name="Value">A finite value or null for a gap.</param>
/// <param name="Label">An optional observation label.</param>
public readonly record struct ChartPoint(string Key, ChartCoordinate Coordinate, double? Value, string? Label = null)
{
    /// <summary>Gets the bar's explicit fill, or empty to use its series color.</summary>
    public Color BarColor { get; init; }
}

/// <summary>A labeled part of a circular chart.</summary>
/// <param name="Key">The stable slice key.</param>
/// <param name="Label">The displayed label.</param>
/// <param name="Value">The finite nonnegative weight.</param>
/// <param name="Color">An explicit color, or empty to use the chart palette.</param>
public readonly record struct ChartSlice(string Key, string Label, double Value, Color Color = default);

/// <summary>The geometry of a Cartesian series.</summary>
public enum ChartSeriesKind
{
    /// <summary>Straight connected segments separated by gaps.</summary>
    Line,
    /// <summary>Connected segments and fill to a baseline per contiguous run.</summary>
    Area,
    /// <summary>Independent markers.</summary>
    Scatter,
    /// <summary>Bars whose orientation and grouping are chosen by the plot.</summary>
    Bar,
}

/// <summary>A marker used for visible observations.</summary>
public enum ChartMarker
{
    /// <summary>The default for the form and series position.</summary>
    Automatic,
    /// <summary>No marker on a connected series.</summary>
    None,
    /// <summary>A circular marker.</summary>
    Circle,
    /// <summary>A square marker.</summary>
    Square,
    /// <summary>A diamond marker.</summary>
    Diamond,
    /// <summary>A triangular marker.</summary>
    Triangle,
}

/// <summary>The stroke pattern for a connected series.</summary>
public enum ChartStroke
{
    /// <summary>A pattern chosen from the series' position.</summary>
    Automatic,
    /// <summary>An uninterrupted stroke.</summary>
    Solid,
    /// <summary>A dashed stroke.</summary>
    Dashed,
    /// <summary>A dotted stroke.</summary>
    Dotted,
}

/// <summary>Appearance of one series. Empty colors resolve through the plot palette.</summary>
public sealed record ChartSeriesStyle
{
    /// <summary>Gets the dataset's explicit color.</summary>
    public Color Color { get; init; }
    /// <summary>Gets the optional outline color of markers.</summary>
    public Color MarkerOutline { get; init; }
    /// <summary>Gets the width of series strokes in logical units.</summary>
    public float StrokeWidth { get; init; } = 2;
    /// <summary>Gets the style of series strokes.</summary>
    public ChartStroke Stroke { get; init; }
    /// <summary>Gets the style of point markers.</summary>
    public ChartMarker Marker { get; init; }
    /// <summary>Gets the diameter or width of a marker in logical units.</summary>
    public float MarkerSize { get; init; } = 6;
    /// <summary>Gets the opacity of the area fill, from zero to one.</summary>
    public float AreaOpacity { get; init; } = 0.24f;
}

/// <summary>An immutable named series of observations.</summary>
public sealed class ChartSeries
{
    private readonly ChartPoint[] _points;

    /// <summary>Copies the observations and sets the visual form. Area baseline defaults to zero.</summary>
    public ChartSeries(string key, string label, ChartSeriesKind kind, IEnumerable<ChartPoint> points,
        ChartSeriesStyle? style = null, double baseline = 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(points);
        Key = key;
        Label = label;
        Kind = kind;
        Style = style ?? new ChartSeriesStyle();
        Baseline = baseline;
        _points = [.. points];
        Points = Array.AsReadOnly(_points);
    }

    /// <summary>Gets the stable key of this series.</summary>
    public string Key { get; }
    /// <summary>Gets the displayed name.</summary>
    public string Label { get; }
    /// <summary>Gets the visual form.</summary>
    public ChartSeriesKind Kind { get; }
    /// <summary>Gets the copied observations in declaration order.</summary>
    public IReadOnlyList<ChartPoint> Points { get; }
    /// <summary>Gets the series appearance.</summary>
    public ChartSeriesStyle Style { get; }
    /// <summary>Gets the value to which area fills close.</summary>
    public double Baseline { get; }

    internal ReadOnlySpan<ChartPoint> Observations => _points;
}
