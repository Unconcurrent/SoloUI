using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

internal static class ChartPage
{
    private static readonly DateTimeOffset _start = new(2026, 11, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly ChartDomain _groups = ChartDomain.OrderedCategories(
        [new("build", "Build"), new("test", "Test"), new("ship", "Ship")]);

    internal static Control Create()
    {
        var trends = CreateTrends();
        var tabs = new TabView
        {
            Dock = Edges.Fill,
            Pages =
            [
                new TabPage { Text = "Trends", Content = trends },
                new TabPage { Text = "Scatter", Content = CreateScatter() },
                new TabPage { Text = "Columns", Content = CreateBars(horizontal: false, ChartBarMode.Grouped) },
                new TabPage { Text = "Bars", Content = CreateBars(horizontal: true, ChartBarMode.Stacked) },
                new TabPage { Text = "Pie", Content = CreateCircle(doughnut: false) },
                new TabPage { Text = "Doughnut", Content = CreateCircle(doughnut: true) },
            ],
        };
        return tabs;
    }

    private static Panel CreateTrends()
    {
        var trend = new Chart
        {
            Dock = Edges.Fill,
            Name = "ThroughputChart",
            Plot = TrendPlot(0),
            Options = new()
            {
                Title = "Throughput by hour",
                DomainAxis = new() { Title = "UTC", Format = "HH:mm" },
                ValueAxis = new() { Title = "Jobs per minute", Format = "F0" },
                PanAndZoom = true,
                InteractiveLegend = true,
            },
        };
        var reset = new Button { Text = "Reset zoom", Style = ButtonStyle.Secondary };
        reset.Click += (_, _) => { trend.ResetViewport(); return default; };
        int offset = 0;
        var next = new Button { Text = "Next hour", Style = ButtonStyle.Secondary };
        next.Click += (_, _) => { trend.ReplacePlot(TrendPlot(++offset)); return default; };
        var buttons = new StackPanel
        {
            Dock = Edges.Top,
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Controls = [reset, next],
        };
        var instructions = new Label
        {
            Dock = Edges.Top,
            Text = "Ctrl+wheel to zoom, drag to pan. Use the arrows and Enter to select, or toggle a series in the legend.",
        };
        return new Panel { Controls = [instructions, buttons, trend] };
    }

    private static ChartPlot TrendPlot(int offset)
    {
        var finished = new ChartPoint[12];
        var queued = new ChartPoint[12];
        for (int index = 0; index < finished.Length; index++)
        {
            int hour = offset + index;
            string key = FormattableString.Invariant($"hour-{hour}");
            var time = new ChartCoordinate(_start.AddHours(hour));
            finished[index] = new(key, time, hour % 7 == 4 ? null : 20 + ((hour * 7) % 17));
            queued[index] = new(key, time, hour % 5 == 3 ? null : 12 + ((hour * 11) % 17));
        }
        return ChartPlot.Cartesian(ChartDomain.Calendar(),
        [
            new("queued", "Queued", ChartSeriesKind.Area, queued),
            new("completed", "Completed", ChartSeriesKind.Line, finished, new() { Marker = ChartMarker.Circle }),
        ]);
    }

    private static Chart CreateScatter() => new()
    {
        Dock = Edges.Fill,
        Plot = ChartPlot.Cartesian(ChartDomain.Numeric(),
        [
            new("current", "Current run", ChartSeriesKind.Scatter,
                [new("a", new(2d), 3), new("b", new(4d), 5.5), new("c", new(4d), 5.5), new("d", new(7d), 4)],
                new() { Marker = ChartMarker.Diamond, MarkerSize = 10, MarkerOutline = Color.DarkSlateGray }),
            new("reference", "Reference", ChartSeriesKind.Scatter,
                [new("e", new(1d), 1), new("f", new(2d), 2), new("g", new(8d), 8)],
                new() { Marker = ChartMarker.Square, StrokeWidth = 1 }),
        ]),
        Options = new()
        {
            Title = "Jobs compared by runtime and memory",
            DomainAxis = new() { Title = "Runtime (s)", Range = new(0d, 10d) },
            ValueAxis = new() { Title = "Memory (MB)", Range = new(0d, 10d) },
            Legend = ChartLegendPlacement.Right,
        },
    };

    private static Chart CreateBars(bool horizontal, ChartBarMode mode) => new()
    {
        Dock = Edges.Fill,
        Plot = ChartPlot.BarChart(_groups,
        [
            new("a", "Baseline", ChartSeriesKind.Bar,
                [new("build", new("build"), 5), new("test", new("test"), -4), new("ship", new("ship"), 8)]),
            new("b", "Current", ChartSeriesKind.Bar,
                [new("build", new("build"), 3), new("test", new("test"), -2), new("ship", new("ship"), -5)]),
        ], mode, horizontal),
        Options = new()
        {
            Title = horizontal ? "Signed stack by stage" : "Grouped changes by stage",
            DomainAxis = new() { Title = "Stage" },
            ValueAxis = new() { Title = "Jobs gained or lost" },
            InteractiveLegend = true,
        },
    };

    private static Panel CreateCircle(bool doughnut)
    {
        ChartSlice[] slices = [new("build", "Build", 12), new("test", "Test", 6), new("ship", "Ship", 4), new("idle", "Idle", 0)];
        var chart = new Chart
        {
            Dock = Edges.Fill,
            Plot = ChartPlot.Circular(slices, doughnut),
            Options = new()
            {
                Title = doughnut ? "Work by stage" : "Time by stage",
                SliceLabels = doughnut ? ChartSliceLabels.Category : ChartSliceLabels.Percentage,
                StartAngle = 30,
                InteractiveLegend = true,
            },
        };
        var empty = new Button { Text = "Show zero weights", Style = ButtonStyle.Secondary, Dock = Edges.Top };
        bool showingEmpty = false;
        empty.Click += (_, _) =>
        {
            showingEmpty = !showingEmpty;
            chart.ReplacePlot(ChartPlot.Circular(showingEmpty ? [.. slices.Select(slice => slice with { Value = 0 })] : slices, doughnut));
            empty.Text = showingEmpty ? "Restore weights" : "Show zero weights";
            return default;
        };
        return new Panel { Controls = [empty, chart] };
    }
}
