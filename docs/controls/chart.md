# Chart

`Chart` displays keyed observations. Use `ChartPlot.Cartesian` for line, area and scatter, `ChartPlot.BarChart` for grouped or signed-stacked columns and horizontal bars, and `ChartPlot.Circular` for pie and doughnut.

For one value per category, use the built-in [BarChart](bar-chart.md) directly. It takes labels,
values and colors without requiring a plot or any drawing code.

## Plot a sequence of values

```csharp
double?[] readings = [1, 2, null, 4, 3];
var chart = new Chart { Plot = ChartPlot.IndexedLine(readings, "Readings") };
```

`IndexedLine` uses zero-based numeric positions. A null breaks the line and still occupies its position. A sequence of ordinary `double` values works too. Point identity follows sample position across replacements. Use `ChartPlot.Cartesian` with explicit coordinates and keys when the identity belongs to an observation, such as a time-stamped reading in a moving window.

## Rolling a dated chart

This application shows arrivals and departures for four hours. Advance moves the window by an hour and keeps the keys of the overlapping samples. The chart retains a selected key while its sample survives and its series remains visible.

```csharp
using System;
using System.Drawing;
using SoloUI;
using SoloUI.Controls;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application();
        var start = new DateTimeOffset(2026, 10, 10, 8, 0, 0, TimeSpan.Zero);
        int hour = 0;
        var chart = new Chart
        {
            Dock = Edges.Fill,
            Plot = Observations(start, hour),
            Options = new()
            {
                Title = "Station traffic",
                DomainAxis = new() { Title = "UTC", Format = "HH:mm" },
                ValueAxis = new() { Title = "Trains", Format = "F0" },
                InteractiveLegend = true,
                PanAndZoom = true,
            },
        };
        var advance = new Button { Text = "Advance one hour", Dock = Edges.Left };
        advance.Click += (_, _) =>
        {
            chart.ReplacePlot(Observations(start, ++hour));
            return default;
        };
        var reset = new Button { Text = "Reset zoom", Dock = Edges.Left };
        reset.Click += (_, _) => { chart.ResetViewport(); return default; };
        var actions = new Panel { Dock = Edges.Top, Size = new SizeF(480, 40), Controls = [advance, reset] };
        using var window = new Window
        {
            Title = "Station traffic",
            Size = new SizeF(760, 460),
            Controls = [actions, chart],
        };
        return app.Run(window).IsSuccess ? 0 : 1;
    }

    private static ChartPlot Observations(DateTimeOffset start, int hour)
    {
        var arrivals = new ChartPoint[4];
        var departures = new ChartPoint[4];
        for (int index = 0; index < arrivals.Length; index++)
        {
            int sample = hour + index;
            string key = FormattableString.Invariant($"hour-{sample}");
            var position = new ChartCoordinate(start.AddHours(sample));
            arrivals[index] = new(key, position, 8 + ((sample * 3) % 9));
            departures[index] = new(key, position, sample % 5 == 0 ? null : 7 + ((sample * 2) % 8));
        }
        return ChartPlot.Cartesian(ChartDomain.Calendar(),
        [
            new("arrivals", "Arrivals", ChartSeriesKind.Area, arrivals),
            new("departures", "Departures", ChartSeriesKind.Line, departures, new() { Marker = ChartMarker.Circle }),
        ]);
    }
}
```

Hover a point to read its value. Click to select it, or press Tab to focus the plot, use the arrow keys and press Enter or Space. Escape clears the selection. The legend entries toggle series or slices. Hold Ctrl while scrolling to zoom, then drag to pan. Wheel motion can continue to an enclosing scroller when the zoom limit is reached.

## Choose a domain and a chart form

| Form | Accepted domain and values |
| --- | --- |
| Line, area | Numeric, calendar or ordered category. Null values split connected runs. A logarithmic value axis requires positive values and a positive area baseline. |
| Scatter | Numeric or calendar. Equal positions are allowed. Specify marker shape, size and outline in `ChartSeriesStyle`. |
| Column, horizontal bar | Ordered category with at most one observation per series and category. Signed stacks accumulate above and below zero independently. |
| Pie, doughnut | Labeled nonnegative weights. Zero weights produce no sector. Choose category, weight or percentage labels. |

Use `ChartDomain.OrderedCategories` to declare category keys and labels separately. Duplicate labels are allowed. Set `Range`, `Reversed`, `Ticks` and `Format` on either axis through `ChartAxisOptions`. Calendar coordinates are ordered by their UTC instant and displayed in `DisplayTimeZone`.

Assign `Configuration = (plot, options)` to author the plot and its axis ranges together. The live designer applies and resets the pair as one property. Ordinary `Plot` and `Options` setters also record compatible initial values. Use `ReplacePlot(plot, options)` to update the live chart while preserving its startup configuration. For generated designer code, use a named culture. Customized .NET culture formatting can be supplied with runtime options.

Model construction copies input and indexes keys. Cartesian samples are sorted by domain and by declaration order at equal positions. Viewport preparation searches each series for the visible range and retains neighboring endpoints for crossing lines. Stacked bars reset accumulation only for categories that reach the plot. Scatter hover consults the local spatial tile. Hover formats and shapes the current description in reusable buffers. Painting cost depends on the number and style of the visible marks. Use a bounded rolling window for a display that does not need older observations.
