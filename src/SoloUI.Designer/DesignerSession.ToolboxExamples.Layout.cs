using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly Color _emptyContainerPreviewBackground = Color.FromArgb(155, 159, 166);

    private static Func<Control>? ReadStockLayoutTry(DesignTable table)
    {
        if (ReferenceEquals(table, Panel.DesignInfo)) { return CreatePanelTryExample; }
        if (ReferenceEquals(table, StackPanel.DesignInfo)) { return CreateStackTryExample; }
        if (ReferenceEquals(table, Grid.DesignInfo)) { return CreateGridTryExample; }
        return ReferenceEquals(table, GridCell<Control>.DesignInfo) ? CreateGridCellTryExample : null;
    }

    private static Panel CreatePanelExample() => new()
    {
        Name = "PreviewPanel",
        Size = new(0, 86),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static StackPanel CreatePanelTryExample()
    {
        var body = new Panel
        {
            Name = "PreviewPanel",
            UseThemeBackground = true,
            Padding = new Thickness(6),
            HorizontalAlignment = Alignment.Stretch,
            Size = new(0, 86),
            Controls =
            [
                new Label { Text = "Docked header", Dock = Edges.Top },
                new Label { Text = "Docked footer", Dock = Edges.Bottom },
                new Button { Text = "Fill area", Dock = Edges.Fill, Style = ButtonStyle.Secondary },
            ],
        };
        var resize = new Button { Text = "Resize panel", Style = ButtonStyle.Ghost };
        resize.Click += (_, _) => { body.Size = new(0, body.Size.Height == 86 ? 114 : 86); return default; };
        return PreviewStack(body, resize);
    }

    private static Grid CreateGridExample() => new()
    {
        Name = "PreviewGrid",
        Size = new(0, 68),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static StackPanel CreateGridTryExample() => BuildPreviewGrid("PreviewGrid", "Fixed", "Flexible", cellName: "");

    internal static Color GridCellToolboxFill => _emptyContainerPreviewBackground;

    private static GridCell<Control> CreateGridCellExample() => new()
    {
        Name = "PreviewGridCell",
        Size = new(0, 48),
        BackColor = GridCellToolboxFill,
    };

    private static StackPanel CreateGridCellTryExample() =>
        BuildPreviewGrid("PreviewGridCellOwner", "Cell content", "Neighbor", "PreviewGridCell");

    private static StackPanel BuildPreviewGrid(string name, string first, string second, string cellName)
    {
        var grid = new Grid
        {
            Name = name,
            Columns = 2,
            HorizontalAlignment = Alignment.Stretch,
            Controls =
            [
                new GridCell<Control>
                {
                    Name = cellName,
                    Row = 0,
                    Column = 0,
                    Content = new Button { Text = first, Style = ButtonStyle.Secondary },
                },
                new GridCell<Control> { Row = 0, Column = 1, Content = new Label { Text = second } },
            ],
        };
        var resize = new Button { Text = "Change tracks", Style = ButtonStyle.Ghost };
        resize.Click += (_, _) =>
        {
            grid.ColumnWidths = grid.ColumnWidths.Count == 0 ? [GridLength.Fixed(94), GridLength.Share()] : [];
            return default;
        };
        return PreviewStack(grid, resize);
    }

    private static StackPanel CreateStackExample() => new()
    {
        Name = "PreviewStackPanel",
        Size = new(0, 68),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static StackPanel CreateStackTryExample()
    {
        var stack = new StackPanel
        {
            Name = "PreviewStackPanel",
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            Controls = [new Label { Text = "One" }, new Label { Text = "Two" }, new Label { Text = "Three" }],
        };
        var axis = new Button { Text = "Switch axis", Style = ButtonStyle.Ghost };
        axis.Click += (_, _) =>
        {
            stack.Orientation = stack.Orientation == Orientation.Horizontal ? Orientation.Vertical : Orientation.Horizontal;
            return default;
        };
        return PreviewStack(stack, axis);
    }

    private static GroupBox CreateGroupExample() => new()
    {
        Name = "PreviewGroupBox",
        Text = "Account",
        Size = new SizeF(0, 60),
        HorizontalAlignment = Alignment.Stretch,
    };

    private static GroupBox CreateGroupTryExample()
    {
        var group = CreateGroupExample();
        group.Content = new TextBox { Text = "Ada", HorizontalAlignment = Alignment.Stretch };
        return group;
    }

    private static ScrollBar CreateScrollBarExample() => new() { Name = "PreviewScrollBar", Size = new(0, 64) };

    private static StackPanel CreateScrollBarTryExample()
    {
        var bar = new ScrollBar
        {
            Name = "PreviewScrollBar",
            Orientation = Orientation.Horizontal,
            Maximum = 100,
            Value = 20,
            ViewportSize = 30,
            HorizontalAlignment = Alignment.Stretch,
        };
        var readout = new Label { Text = "Position 20" };
        bar.ValueChanged += (_, _) =>
        {
            readout.Text = FormattableString.Invariant($"Position {bar.Value:F0}");
            return default;
        };
        return PreviewStack(bar, readout);
    }

    private static ScrollView CreateScrollExample() => new()
    {
        Name = "PreviewScrollView",
        Size = new(0, 90),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static ScrollView CreateScrollTryExample()
    {
        var example = CreateScrollExample();
        example.BackColor = Color.Empty;
        example.Content = PreviewStack(
            new Label { Text = "Coral" }, new Label { Text = "Gold" }, new Label { Text = "Mint" },
            new Label { Text = "Sage" }, new Label { Text = "Indigo" }, new Label { Text = "Slate" });
        return example;
    }

    private static SplitView CreateSplitExample() => new()
    {
        Name = "PreviewSplitView",
        Size = new(0, 78),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static SplitView CreateSplitTryExample() => new()
    {
        Name = "PreviewSplitView",
        Size = new(0, 78),
        HorizontalAlignment = Alignment.Stretch,
        SplitterPosition = 90,
        First = new Panel { UseThemeBackground = true, Controls = [new Label { Text = "First", Location = new PointF(6, 6) }] },
        Second = new Panel { Controls = [new Label { Text = "Second", Location = new PointF(6, 6) }] },
    };

    private static TabView CreateTabPageExample() => new()
    {
        Name = "PreviewTabPageOwner",
        Size = new(0, 92),
        HorizontalAlignment = Alignment.Stretch,
        Pages = [new TabPage { Name = "PreviewTabPage", Text = ToolboxPageCaption }],
    };

    private static TabView CreateTabPageTryExample() => BuildPreviewTabs("PreviewTabPageOwner", "PreviewTabPage");

    private static TabView CreateTabViewExample() => new()
    {
        Name = "PreviewTabView",
        Size = new(0, 92),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static TabView CreateTabViewTryExample() => BuildPreviewTabs("PreviewTabView", "");

    private static TabView BuildPreviewTabs(string name, string pageName) => new()
    {
        Name = name,
        Size = new(0, 92),
        HorizontalAlignment = Alignment.Stretch,
        Pages =
        [
            new TabPage { Name = pageName, Text = "Notes", Content = new TextBox { Text = "Draft" } },
            new TabPage { Text = "Details", CanClose = true, Content = new Label { Text = "Second page" } },
        ],
    };
}
