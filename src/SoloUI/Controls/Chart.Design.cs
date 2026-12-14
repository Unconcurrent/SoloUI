using System.Globalization;

namespace SoloUI.Controls;

public sealed partial class Chart
{
    /// <summary>Gets the typed design declarations and event bindings for a chart.</summary>
    public static new DesignTable<Chart> DesignInfo { get; } = DesignTable.Extend<Chart>(ChartControl.DesignInfo, static () => new Chart())
        .Value(nameof(Configuration), static chart => chart.Configuration, static (chart, value) => chart.Configuration = value,
            static (Chart chart, out (ChartPlot Plot, ChartOptions Options) value) => chart.ReadAuthoredConfiguration(out value),
            static chart => chart.ApplyPlot(ChartPlot.Empty, ChartOptions.Default, DeclaredChange.Reset), ChartCodeWriter.Configuration)
        .CodeOnly(nameof(Plot), "Authored together with the axis options in Configuration.")
        .CodeOnly(nameof(Options), "Authored together with the dataset in Configuration.")
        .CodeOnly(nameof(SelectedPoint), "Selection belongs to the current interaction.")
        .Event<EventArgs>(nameof(SelectionChanged), static (chart, handler) => chart.SelectionChanged += handler,
            static (chart, handler) => chart.SelectionChanged -= handler, isDefault: false)
        .Event<ChartPointEventArgs>(nameof(PointActivated), static (chart, handler) => chart.PointActivated += handler,
            static (chart, handler) => chart.PointActivated -= handler, isDefault: true)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;
}

internal static class ChartCodeWriter
{
    private const string _scope = "global::SoloUI.Controls.";

    internal static string Configuration(DesignWriteContext context, (ChartPlot Plot, ChartOptions Options) value) =>
        $"({Plot(context, value.Plot)}, {Options(context, value.Options)})";

    private static string Plot(DesignWriteContext context, ChartPlot plot)
    {
        string expression;
        if (plot.Domain is not { } domain)
        {
            var slices = plot.Slices.Select(slice =>
                $"new {_scope}ChartSlice({Quote(context, slice.Key)}, {Quote(context, slice.Label)}, " +
                $"{Number(slice.Value)}, {CodeWriters.Color(context, slice.Color)})");
            expression = $"{_scope}ChartPlot.Circular([{string.Join(", ", slices)}], {Boolean(plot.Kind == ChartPlotKind.Doughnut)})";
        }
        else
        {
            string axes = Domain(context, domain);
            string series = $"[{string.Join(", ", plot.Series.Select(value => Series(context, value)))}]";
            expression = plot.IsBar
                ? $"{_scope}ChartPlot.BarChart({axes}, {series}, {_scope}ChartBarMode.{plot.BarMode}, " +
                    $"{Boolean(plot.Kind == ChartPlotKind.Bars)})"
                : $"{_scope}ChartPlot.Cartesian({axes}, {series}, {_scope}ChartScale.{plot.ValueScale})";
        }
        return context.SharedResource(plot, expression);
    }

    private static string Domain(DesignWriteContext context, ChartDomain domain) => domain.Kind switch
    {
        ChartDomainKind.Calendar => $"{_scope}ChartDomain.Calendar()",
        ChartDomainKind.Numeric => $"{_scope}ChartDomain.Numeric({_scope}ChartScale.{domain.Scale})",
        _ => $"{_scope}ChartDomain.OrderedCategories([" + string.Join(", ", domain.Categories.Select(category =>
            $"new {_scope}ChartCategory({Quote(context, category.Key)}, {Quote(context, category.Label)})")) + "])",
    };

    private static string Series(DesignWriteContext context, ChartSeries value)
    {
        var points = value.Points.Select(point =>
            $"new {_scope}ChartPoint({Quote(context, point.Key)}, {Coordinate(context, point.Coordinate)}, " +
            $"{(point.Value is { } number ? Number(number) : "null")}, {Quote(context, point.Label)})" +
            (point.BarColor.IsEmpty ? string.Empty : $" {{ BarColor = {CodeWriters.Color(context, point.BarColor)} }}"));
        return $"new {_scope}ChartSeries({Quote(context, value.Key)}, {Quote(context, value.Label)}, " +
            $"{_scope}ChartSeriesKind.{value.Kind}, [{string.Join(", ", points)}], " +
            $"{Style(context, value.Style)}, {Number(value.Baseline)})";
    }

    private static string Style(DesignWriteContext context, ChartSeriesStyle value) =>
        $"new {_scope}ChartSeriesStyle {{ Color = {CodeWriters.Color(context, value.Color)}, " +
        $"MarkerOutline = {CodeWriters.Color(context, value.MarkerOutline)}, " +
        $"StrokeWidth = {CodeWriters.Number(context, value.StrokeWidth)}, " +
        $"Stroke = {_scope}ChartStroke.{value.Stroke}, Marker = {_scope}ChartMarker.{value.Marker}, " +
        $"MarkerSize = {CodeWriters.Number(context, value.MarkerSize)}, AreaOpacity = {CodeWriters.Number(context, value.AreaOpacity)} }}";

    private static string Options(DesignWriteContext context, ChartOptions value) =>
        $"new {_scope}ChartOptions {{ Title = {Quote(context, value.Title)}, EmptyText = {Quote(context, value.EmptyText)}, " +
        $"DomainAxis = {Axis(context, value.DomainAxis)}, ValueAxis = {Axis(context, value.ValueAxis)}, " +
        $"Culture = {Culture(context, value.Culture)}, " +
        $"DisplayTimeZone = {TimeZone(context, value.DisplayTimeZone)}, " +
        $"Legend = {_scope}ChartLegendPlacement.{value.Legend}, InteractiveLegend = {Boolean(value.InteractiveLegend)}, " +
        $"PointInteraction = {Boolean(value.PointInteraction)}, PanAndZoom = {Boolean(value.PanAndZoom)}, " +
        $"ZoomModifiers = (global::SoloUI.Input.KeyModifiers){CodeWriters.WholeNumber(context, (int)value.ZoomModifiers)}, " +
        $"ShowBaseline = {Boolean(value.ShowBaseline)}, StartAngle = {Number(value.StartAngle)}, " +
        $"InnerRadius = {CodeWriters.Number(context, value.InnerRadius)}, SliceLabels = {_scope}ChartSliceLabels.{value.SliceLabels} }}";

    private static string Axis(DesignWriteContext context, ChartAxisOptions value) =>
        $"new {_scope}ChartAxisOptions {{ Title = {Quote(context, value.Title)}, Range = {Range(context, value.Range)}, " +
        $"Reversed = {Boolean(value.Reversed)}, ShowGrid = {Boolean(value.ShowGrid)}, " +
        $"Ticks = {CodeWriters.WholeNumber(context, value.Ticks)}, Format = {Quote(context, value.Format)} }}";

    private static string Coordinate(DesignWriteContext context, ChartCoordinate value)
    {
        string literal = value.Kind switch
        {
            ChartDomainKind.Calendar when value.Instant is { } instant => FormattableString.Invariant(
                $"new global::System.DateTimeOffset({instant.Ticks}L, new global::System.TimeSpan({instant.Offset.Ticks}L))"),
            ChartDomainKind.Category => Quote(context, value.CategoryKey),
            _ => Number(value.Number.GetValueOrDefault()),
        };
        return $"new {_scope}ChartCoordinate({literal})";
    }

    private static string Range(DesignWriteContext context, ChartAxisRange? value) => value is { } range
        ? $"new {_scope}ChartAxisRange({Coordinate(context, range.Minimum)}, {Coordinate(context, range.Maximum)})" : "null";

    private static string Culture(DesignWriteContext context, CultureInfo? value) => value is null ? "null"
        : $"global::System.Globalization.CultureInfo.GetCultureInfo({Quote(context, value.Name)})";

    private static string TimeZone(DesignWriteContext context, TimeZoneInfo value) => value.Equals(TimeZoneInfo.Utc)
        ? "global::System.TimeZoneInfo.Utc"
        : $"global::System.TimeZoneInfo.FromSerializedString({Quote(context, value.ToSerializedString())})";

    private static string Quote(DesignWriteContext context, string? text) =>
        text is null ? "null" : CodeWriters.StringLiteral(context, text);

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture) + "d";

    private static string Boolean(bool value) => value ? "true" : "false";
}
