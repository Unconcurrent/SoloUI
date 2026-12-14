using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

internal static class DisplayPages
{
    internal static Control Progress()
    {
        ProgressBar progress = new() { Value = 0.35, Size = new(320, 4) };
        ProgressBar disabled = new() { Value = 0.7, Enabled = false, Size = new(320, 4) };
        Button advance = new() { Text = "Advance progress" };
        advance.Click += (_, _) => { progress.Value = progress.Value >= 0.9 ? 0 : progress.Value + 0.1; return default; };
        Button animate = new() { Text = "Toggle indeterminate animation" };
        animate.Click += (_, _) => { progress.IsIndeterminate = !progress.IsIndeterminate; return default; };
        return new StackPanel
        {
            Padding = new(16),
            Spacing = 16,
            CrossAlignment = Alignment.Start,
            Controls = [new Label { Text = "ProgressBar: completed fraction, disabled state and travelling segment" },
                progress, disabled, advance, animate],
        };
    }

    internal static Control Separators() => new StackPanel
    {
        Padding = new(16),
        Spacing = 12,
        Controls =
        [
            new Label { Text = "Horizontal separators fill the row; vertical separators divide neighbouring items." },
            new Separator(),
            new StackPanel
            {
                Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center,
                Controls = [new Label { Text = "Library" }, new Separator { Orientation = Orientation.Vertical },
                    new Label { Text = "Albums" }, new Separator { Orientation = Orientation.Vertical },
                    new Label { Text = "Tracks" }],
            },
        ],
    };

    internal static Control Status()
    {
        StatusBarSegment status = new() { Text = "Ready. Select and copy this status text." };
        Button change = new() { Text = "Change status" };
        change.Click += (_, _) => { status.Text = "Last action completed."; return default; };
        return new Panel
        {
            Padding = new(16),
            Controls =
            [
                new StatusBar { Dock = Edges.Bottom, Controls = [status,
                    new StatusBarSegment { Text = "Online", HorizontalAlignment = Alignment.End, ToolTipText = "Connection status" }] },
                new StackPanel { Dock = Edges.Fill, Spacing = 12, CrossAlignment = Alignment.Start,
                    Controls = [new Label { Text = "StatusBar: small selectable text and an end-aligned segment" }, change] },
            ],
        };
    }

    internal static Control ToolTips() => new StackPanel
    {
        Padding = new(16),
        Spacing = 16,
        CrossAlignment = Alignment.Start,
        Controls =
        [
            new Label { Text = "Rest the pointer for half a second. Move, press a key or leave to dismiss." },
            new Button { Text = "Plain tooltip", ToolTipText = "A short explanation, using the theme's small font." },
            new Button
            {
                Text = "Custom tooltip",
                ToolTip = new Chart
                {
                    Size = new(304, 196),
                    Plot = ChartPlot.Circular([new("build", "Build", 12), new("test", "Test", 7), new("ship", "Ship", 5)]),
                    Options = new()
                    {
                        Title = "Time by stage",
                        Legend = ChartLegendPlacement.Right,
                        SliceLabels = ChartSliceLabels.Percentage,
                        PointInteraction = false,
                    },
                },
            },
        ],
    };

    internal static Control TitleBar() => new StackPanel
    {
        Padding = new(16),
        Spacing = 16,
        Controls =
        [
            new Label { Text = "Client title bar: these caption buttons act on this showcase window." },
            new TitleBar(),
            new Label { Text = "The framework inserts this band automatically when the desktop supplies no title bar." },
            new Label { Text = "Drag the caption to move; double-click to maximize or restore. Caption buttons never take focus." },
        ],
    };
}
