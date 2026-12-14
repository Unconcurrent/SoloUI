using System.Globalization;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>An authored range for an axis, expressed in that axis's domain.</summary>
/// <param name="Minimum">The first value before axis reversal.</param>
/// <param name="Maximum">The last value before axis reversal.</param>
public readonly record struct ChartAxisRange(ChartCoordinate Minimum, ChartCoordinate Maximum)
{
    /// <summary>Creates a numerical range.</summary>
    public ChartAxisRange(double minimum, double maximum) : this(new ChartCoordinate(minimum), new ChartCoordinate(maximum))
    {
    }

    /// <summary>Creates a calendar range.</summary>
    public ChartAxisRange(DateTimeOffset minimum, DateTimeOffset maximum) : this(new ChartCoordinate(minimum), new ChartCoordinate(maximum))
    {
    }
}

/// <summary>Presentation and optional range for one chart axis.</summary>
public sealed record ChartAxisOptions
{
    /// <summary>Gets the optional axis caption.</summary>
    public string Title { get; init; } = "";
    /// <summary>Gets the explicit range, or null to fit the visible dataset.</summary>
    public ChartAxisRange? Range { get; init; }
    /// <summary>Gets whether the display reverses the order of this axis.</summary>
    public bool Reversed { get; init; }
    /// <summary>Gets whether ticks draw grid lines through the plot.</summary>
    public bool ShowGrid { get; init; } = true;
    /// <summary>Gets the target tick count. Zero adapts the density to the available space.</summary>
    public int Ticks { get; init; }
    /// <summary>Gets the optional .NET format string for numerical or calendar labels.</summary>
    public string? Format { get; init; }
}

/// <summary>Defines where the plot places its legend.</summary>
public enum ChartLegendPlacement
{
    /// <summary>The chart hides its legend.</summary>
    Hidden,
    /// <summary>Below the plot.</summary>
    Bottom,
    /// <summary>To the right of the plot.</summary>
    Right,
    /// <summary>Above the plot.</summary>
    Top,
    /// <summary>To the left of the plot.</summary>
    Left,
}

/// <summary>The text to draw on a circular sector.</summary>
public enum ChartSliceLabels
{
    /// <summary>No sector labels.</summary>
    None,
    /// <summary>The displayed category label.</summary>
    Category,
    /// <summary>The original numerical weight.</summary>
    Value,
    /// <summary>The normalized share expressed as a percentage.</summary>
    Percentage,
}

/// <summary>The authored presentation of a chart. Changes are assigned as one snapshot.</summary>
public sealed record ChartOptions
{
    /// <summary>Gets the chart title.</summary>
    public string Title { get; init; } = "";
    /// <summary>Gets the text shown when no data can be drawn, or null to use the localized default.</summary>
    public string? EmptyText { get; init; }
    /// <summary>Gets the domain axis settings.</summary>
    public ChartAxisOptions DomainAxis { get; init; } = new();
    /// <summary>Gets the numerical value axis settings.</summary>
    public ChartAxisOptions ValueAxis { get; init; } = new();
    /// <summary>Gets the value-label format culture, or null to use the current culture.</summary>
    public CultureInfo? Culture { get; init; }
    /// <summary>Gets the time zone in which calendar labels are displayed.</summary>
    public TimeZoneInfo DisplayTimeZone { get; init; } = TimeZoneInfo.Utc;
    /// <summary>Gets the placement of the legend.</summary>
    public ChartLegendPlacement Legend { get; init; } = ChartLegendPlacement.Bottom;
    /// <summary>Gets whether the legend can toggle the visibility of entries.</summary>
    public bool InteractiveLegend { get; init; }
    /// <summary>Gets whether points can receive hover, focus and selection.</summary>
    public bool PointInteraction { get; init; } = true;
    /// <summary>Gets whether an eligible Cartesian plot supports dragging and modifier-wheel zoom.</summary>
    public bool PanAndZoom { get; init; }
    /// <summary>Gets the modifier combination required for wheel zoom.</summary>
    public KeyModifiers ZoomModifiers { get; init; } = KeyModifiers.Control;
    /// <summary>Gets whether the Cartesian baseline is drawn.</summary>
    public bool ShowBaseline { get; init; } = true;
    /// <summary>Gets the clockwise start angle in degrees, starting at the top when zero.</summary>
    public double StartAngle { get; init; }
    /// <summary>Gets the doughnut hole radius as a fraction of the outside radius.</summary>
    public float InnerRadius { get; init; } = 0.55f;
    /// <summary>Gets what each circular sector can display inside the plot.</summary>
    public ChartSliceLabels SliceLabels { get; init; }

    internal static ChartOptions Default { get; } = new();

    internal ChartOptions Validate(ChartPlot plot)
    {
        ArgumentNullException.ThrowIfNull(Title);
        ArgumentNullException.ThrowIfNull(DomainAxis);
        ArgumentNullException.ThrowIfNull(ValueAxis);
        ArgumentNullException.ThrowIfNull(DisplayTimeZone);
        const KeyModifiers known = KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta;
        if ((ZoomModifiers & ~known) != 0 || PanAndZoom && ZoomModifiers == KeyModifiers.None
            || !Enum.IsDefined(Legend) || !Enum.IsDefined(SliceLabels)
            || !double.IsFinite(StartAngle) || !float.IsFinite(InnerRadius) || InnerRadius is <= 0 or >= 1)
        {
            throw new ArgumentException("Chart legend, zoom and sector settings must be valid.");
        }

        if (plot.Domain is not { } domain && (DomainAxis.Range.HasValue || ValueAxis.Range.HasValue))
        {
            throw new ArgumentException("A circular chart has no axis range.");
        }
        if (plot.Domain is { } current)
        {
            ValidateAxis(DomainAxis, current);
        }
        else { ValidateAxis(DomainAxis, ChartDomain.Numeric()); }
        ValidateAxis(ValueAxis, ChartDomain.Numeric(plot.ValueScale));
        return Culture is { IsReadOnly: false } culture
            ? this with { Culture = CultureInfo.ReadOnly((CultureInfo)culture.Clone()) } : this;
    }

    private void ValidateAxis(ChartAxisOptions options, ChartDomain domain)
    {
        ArgumentNullException.ThrowIfNull(options.Title);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Ticks);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Ticks, 20);
        if (options.Range is { } range &&
            (!domain.TryPosition(range.Minimum, out var minimum) || !domain.TryPosition(range.Maximum, out var maximum)
                || minimum.CompareTo(maximum) >= (domain.Kind == ChartDomainKind.Category ? 1 : 0)))
        {
            throw new ArgumentException("Axis bounds must be ordered and valid for the domain.", nameof(options));
        }

        if (options.Format is not { } format) { return; }
        var culture = Culture ?? CultureInfo.CurrentCulture;
        _ = domain.Kind == ChartDomainKind.Calendar
            ? DateTimeOffset.UnixEpoch.ToString(format, culture) : 0d.ToString(format, culture);
    }
}
