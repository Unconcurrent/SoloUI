using System.Drawing;
using SoloUI;
using SoloUI.Controls;

static class BarChartExample
{
    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var run = app.Run(window);
        if (!run.IsSuccess) throw run.Error;
    }

    public static Window Create(int width = 532) => new()
    {
        Title = "Release planning",
        Size = new(width, 320),
        Padding = new(12),
        Controls = [.. CreateControls()],
    };

    internal static Control[] CreateControls()
    {
        var chart = new BarChart
        {
            Name = "HoursChart",
            Dock = Edges.Fill,
            Title = "Review hours",
            ValueTitle = "Hours",
            Bars =
            [
                new("build", "Build", 8,
                    Color.FromArgb(52, 104, 81)),
                new("test", "Test", 5,
                    Color.FromArgb(52, 104, 81)),
                new("docs", "Docs", 3,
                    Color.FromArgb(186, 105, 73)),
                new("package", "Package", 7,
                    Color.FromArgb(52, 104, 81)),
            ],
        };
        var next = new Button { Name = "NextData", Text = "Compare weeks", Style = ButtonStyle.Secondary };
        var direction = new CheckBox { Name = "HorizontalBars", Text = "Horizontal" };
        var initial = chart.Bars;
        bool comparing = false;
        next.Click += (_, _) =>
        {
            comparing = !comparing;
            chart.Bars = comparing
                ? [new("build", "Build", 2), new("test", "Test", -3, Color.FromArgb(186, 105, 73)),
                    new("docs", "Docs", 0), new("ops", "Ops", 4)]
                : initial;
            chart.Title = comparing ? "Change from last week" : "Review hours";
            next.Text = comparing ? "Show totals" : "Compare weeks";
            return default;
        };
        direction.CheckedChanged += (_, _) =>
        {
            chart.Orientation = direction.IsChecked == true ? Orientation.Horizontal : Orientation.Vertical;
            return default;
        };

        return
        [
            new StackPanel
            {
                Dock = Edges.Top, Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center,
                Spacing = 10, Controls = [next, direction],
            },
            chart,
        ];
    }
}
