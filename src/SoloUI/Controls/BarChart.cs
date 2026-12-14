using System.Drawing;
using System.Globalization;
using System.Text;

namespace SoloUI.Controls;

/// <summary>A named bar in an ordered category dataset.</summary>
/// <param name="Key">A stable, nonempty key unique to the chart.</param>
/// <param name="Label">The displayed category name. Labels may repeat.</param>
/// <param name="Value">The finite signed value relative to zero.</param>
/// <param name="Color">An explicit fill, or empty for the theme palette.</param>
public readonly record struct BarChartItem(string Key, string Label, double Value, Color Color = default);

/// <summary>Displays one value per category as responsive horizontal or vertical bars.</summary>
public sealed class BarChart : ChartControl
{
    private const string _seriesKey = "bars";
    private IReadOnlyList<BarChartItem> _bars = Array.Empty<BarChartItem>();
    private Orientation _orientation = Orientation.Vertical;

    /// <summary>Creates an empty categorical chart.</summary>
    public BarChart() => ApplyPlot(BuildPlot(_bars, _orientation), ChartOptions.Default with { Legend = ChartLegendPlacement.Hidden });

    /// <summary>Gets the immutable snapshot, or copies a new ordered dataset.</summary>
    public IReadOnlyList<BarChartItem> Bars
    {
        get => _bars;
        set
        {
            VerifyMutable();
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(value, _bars)) { return; }
            var copy = Array.AsReadOnly(value.ToArray());
            if (_bars.SequenceEqual(copy)) { return; }
            var plot = BuildPlot(copy, _orientation);
            _bars = copy;
            ApplyPlot(plot, CurrentOptions);
        }
    }

    /// <summary>Gets or sets the direction of a bar measured away from zero.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            VerifyMutable();
            if (!Enum.IsDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_orientation == value) { return; }
            var plot = BuildPlot(_bars, value);
            _orientation = value;
            ApplyPlot(plot, CurrentOptions);
        }
    }

    /// <summary>Gets or sets the heading over the plot.</summary>
    public string Title
    {
        get => CurrentOptions.Title;
        set => ApplyPlot(CurrentPlot, CurrentOptions with { Title = value });
    }

    /// <summary>Gets or sets the title of the ordered category axis.</summary>
    public string CategoryTitle
    {
        get => CurrentOptions.DomainAxis.Title;
        set => ApplyPlot(CurrentPlot, CurrentOptions with { DomainAxis = CurrentOptions.DomainAxis with { Title = value } });
    }

    /// <summary>Gets or sets the title of the numerical value axis.</summary>
    public string ValueTitle
    {
        get => CurrentOptions.ValueAxis.Title;
        set => ApplyPlot(CurrentPlot, CurrentOptions with { ValueAxis = CurrentOptions.ValueAxis with { Title = value } });
    }

    /// <summary>Gets the typed design declarations for one complete bar chart.</summary>
    public static new DesignTable<BarChart> DesignInfo { get; } =
        DesignTable.Extend<BarChart>(ChartControl.DesignInfo, static () => new BarChart())
            .Value(nameof(Bars), static chart => chart.Bars, static (chart, value) => chart.Bars = value,
                static (BarChart chart, out IReadOnlyList<BarChartItem> rows) => (rows = chart.Bars).Count != 0,
                static chart => chart.Bars = [], WriteBars)
            .Value(nameof(Orientation), static chart => chart.Orientation, static (chart, value) => chart.Orientation = value,
                static (BarChart chart, out Orientation orientation) => (orientation = chart.Orientation) != Orientation.Vertical,
                static chart => chart.Orientation = Orientation.Vertical,
                static (_, orientation) => $"global::SoloUI.Orientation.{orientation}")
            .Value(nameof(Title), static chart => chart.Title, static (chart, value) => chart.Title = value,
                static (BarChart chart, out string value) => (value = chart.Title).Length != 0,
                static chart => chart.Title = "", CodeWriters.StringLiteral)
            .Value(nameof(CategoryTitle), static chart => chart.CategoryTitle, static (chart, value) => chart.CategoryTitle = value,
                static (BarChart chart, out string value) => (value = chart.CategoryTitle).Length != 0,
                static chart => chart.CategoryTitle = "", CodeWriters.StringLiteral)
            .Value(nameof(ValueTitle), static chart => chart.ValueTitle, static (chart, value) => chart.ValueTitle = value,
                static (BarChart chart, out string value) => (value = chart.ValueTitle).Length != 0,
                static chart => chart.ValueTitle = "", CodeWriters.StringLiteral)
            .Event<EventArgs>(nameof(SelectionChanged), static (chart, handler) => chart.SelectionChanged += handler,
                static (chart, handler) => chart.SelectionChanged -= handler, isDefault: false)
            .Event<ChartPointEventArgs>(nameof(PointActivated), static (chart, handler) => chart.PointActivated += handler,
                static (chart, handler) => chart.PointActivated -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private static ChartPlot BuildPlot(IReadOnlyList<BarChartItem> rows, Orientation orientation)
    {
        var categories = ChartDomain.OrderedCategories(rows.Select(static row => new ChartCategory(row.Key, row.Label)));
        var points = rows.Select(static row =>
            new ChartPoint(row.Key, new ChartCoordinate(row.Key), row.Value) { BarColor = row.Color });
        return ChartPlot.BarChart(categories, [new(_seriesKey, "Value", ChartSeriesKind.Bar, points)],
            horizontal: orientation == Orientation.Horizontal);
    }

    private static string WriteBars(DesignWriteContext context, IReadOnlyList<BarChartItem> rows)
    {
        var output = new StringBuilder();
        output.AppendLine("[");
        foreach (var row in rows)
        {
            output.AppendLine("                new global::SoloUI.Controls.BarChartItem(");
            WriteString(row.Key);
            WriteString(row.Label);
            output.AppendLine(CultureInfo.InvariantCulture,
                $"                    {row.Value:R}d, {CodeWriters.Color(context, row.Color)}),");
        }
        return output.Append("            ]").ToString();

        void WriteString(string value)
        {
            string literal = CodeWriters.StringLiteral(context, value);
            CodeWriters.AppendBoundedStringExpression(output, literal.AsSpan(1, literal.Length - 2), "                    ");
            output.AppendLine(",");
        }
    }
}
