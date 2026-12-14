using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void BuildStockToolboxCards()
    {
        BuildToolboxGroup(
            (Button.DesignInfo, CreateButtonExample),
            (CheckBox.DesignInfo, CreateCheckExample),
            (Slider.DesignInfo, CreateSliderExample),
            (LinkLabel.DesignInfo, CreateLinkExample),
            (ComboBox.DesignInfo, CreateComboExample),
            (NumericBox.DesignInfo, CreateNumericExample),
            (RadioButton.DesignInfo, CreateRadioExample),
            (Toggle.DesignInfo, CreateToggleExample),
            (ToggleButton.DesignInfo, CreateToggleButtonExample));
        BuildToolboxGroup(
            (Label.DesignInfo, CreateLabelExample),
            (TextBox.DesignInfo, CreateTextBoxExample),
            (TextArea.DesignInfo, CreateTextAreaExample),
            (SearchBox.DesignInfo, CreateSearchExample),
            (DatePicker.DesignInfo, CreateDateExample),
            (Image.DesignInfo, CreateImageExample),
            (PaintBox.DesignInfo, CreatePaintExample),
            (ProgressBar.DesignInfo, CreateProgressExample));
        BuildToolboxGroup(
            (Panel.DesignInfo, CreatePanelExample),
            (Grid.DesignInfo, CreateGridExample),
            (GridCell<Control>.DesignInfo, CreateGridCellExample),
            (StackPanel.DesignInfo, CreateStackExample),
            (GroupBox.DesignInfo, CreateGroupExample),
            (ScrollBar.DesignInfo, CreateScrollBarExample),
            (ScrollView.DesignInfo, CreateScrollExample),
            (SplitView.DesignInfo, CreateSplitExample),
            (TabPage.DesignInfo, CreateTabPageExample),
            (TabView.DesignInfo, CreateTabViewExample));
        BuildToolboxGroup(
            (MenuBar.DesignInfo, CreateMenuBarExample),
            (Menu.DesignInfo, CreateMenuExample),
            (MenuItem.DesignInfo, CreateMenuItemExample),
            (ContextMenu.DesignInfo, static () => new ContextMenuToolboxCard.Specimen()),
            (Popup.DesignInfo, CreatePopupExample),
            (Toolbar.DesignInfo, CreateToolbarExample),
            (Toolbar.Spacer.DesignInfo, CreateSpacerExample),
            (Separator.DesignInfo, CreateSeparatorExample),
            (StatusBar.DesignInfo, CreateStatusBarExample),
            (StatusBarSegment.DesignInfo, CreateStatusSegmentExample),
            (TitleBar.DesignInfo, CreateTitleBarExample));
        BuildToolboxGroup(
            (TreeNode.DesignInfo, CreateTreeNodeExample),
            (TreeView.DesignInfo, CreateTreeViewExample),
            (ListView.DesignInfo, CreateListExample),
            (VirtualListView.DesignInfo, CreateVirtualListExample),
            (VirtualGridView.DesignInfo, CreateVirtualGridExample),
            (TableView.DesignInfo, CreateTableExample),
            (TableColumn.DesignInfo, CreateColumnExample),
            (BarChart.DesignInfo, CreateBarChartExample),
            (Chart.DesignInfo, CreateChartExample));
    }

    private static StackPanel PreviewStack(params Control[] children) => new()
    {
        HorizontalAlignment = Alignment.Stretch,
        Spacing = 6,
        Controls = [.. children],
    };

    private static Func<Control>? ReadStockToolboxTry(DesignTable table)
    {
        if (ReadStockLayoutTry(table) is { } layout) { return layout; }
        if (ReferenceEquals(table, Button.DesignInfo)) { return CreateButtonTryExample; }
        if (ReferenceEquals(table, LinkLabel.DesignInfo)) { return CreateLinkTryExample; }
        if (ReferenceEquals(table, ToggleButton.DesignInfo)) { return CreateToggleButtonExample; }
        if (ReferenceEquals(table, Slider.DesignInfo)) { return CreateSliderExample; }
        if (ReferenceEquals(table, ComboBox.DesignInfo)) { return CreateComboTryExample; }
        if (ReferenceEquals(table, NumericBox.DesignInfo)) { return CreateNumericTryExample; }
        if (ReferenceEquals(table, DatePicker.DesignInfo)) { return CreateDateTryExample; }
        if (ReferenceEquals(table, Label.DesignInfo)) { return CreateLabelTryExample; }
        if (ReferenceEquals(table, ProgressBar.DesignInfo)) { return CreateProgressTryExample; }
        if (ReferenceEquals(table, TextBox.DesignInfo)) { return CreateTextBoxExample; }
        if (ReferenceEquals(table, TextArea.DesignInfo)) { return CreateTextAreaTryExample; }
        if (ReferenceEquals(table, SearchBox.DesignInfo)) { return CreateSearchTryExample; }
        if (ReferenceEquals(table, ScrollView.DesignInfo)) { return CreateScrollTryExample; }
        if (ReferenceEquals(table, ScrollBar.DesignInfo)) { return CreateScrollBarTryExample; }
        if (ReferenceEquals(table, TabView.DesignInfo)) { return CreateTabViewTryExample; }
        if (ReferenceEquals(table, TabPage.DesignInfo)) { return CreateTabPageTryExample; }
        if (ReferenceEquals(table, SplitView.DesignInfo)) { return CreateSplitTryExample; }
        if (ReferenceEquals(table, GroupBox.DesignInfo)) { return CreateGroupTryExample; }
        if (ReferenceEquals(table, BarChart.DesignInfo)) { return CreateBarChartExample; }
        return ReadChoiceToolboxTry(table) ?? ReadCommandToolboxTry(table) ??
            ReadDisplayToolboxTry(table) ?? ReadCollectionToolboxTry(table);
    }

    private static IReadOnlyList<BarChartItem> SampleBars() =>
        [new("mon", "Mon", 18), new("tue", "Tue", 34), new("wed", "Wed", 26)];

    private static BarChart CreateBarChartExample() => new() { Bars = SampleBars(), Size = new(240, 154) };

    private static bool UsesToolboxBackground(DesignTable table) =>
        ReferenceEquals(table, Panel.DesignInfo) ||
        ReferenceEquals(table, StackPanel.DesignInfo) ||
        ReferenceEquals(table, Grid.DesignInfo) ||
        ReferenceEquals(table, ScrollView.DesignInfo) ||
        ReferenceEquals(table, TabView.DesignInfo) ||
        ReferenceEquals(table, Image.DesignInfo) ||
        ReferenceEquals(table, PaintBox.DesignInfo) ||
        ReferenceEquals(table, ListView.DesignInfo) ||
        ReferenceEquals(table, VirtualListView.DesignInfo) ||
        ReferenceEquals(table, VirtualGridView.DesignInfo) ||
        ReferenceEquals(table, TableView.DesignInfo) ||
        ReferenceEquals(table, TreeView.DesignInfo) ||
        ReferenceEquals(table, SplitView.DesignInfo);

    private static Button CreateButtonExample() =>
        new() { Text = "Try this button", Name = "PreviewButton", Style = ButtonStyle.Primary };

    private static Button CreateButtonTryExample()
    {
        var button = CreateButtonExample();
        button.Click += (_, _) => { button.Text = "Button clicked"; return default; };
        return button;
    }

    private static Slider CreateSliderExample() =>
        new() { Name = "PreviewSlider", Minimum = 0, Maximum = 10, Value = 4, Size = new(0, 30) };

    private static TextBox CreateTextBoxExample() => new() { Text = "Draft note", Name = "PreviewTextBox" };

    private static TreeView CreateTreeNodeExample() => CreateTreeNodeRowsExample(populated: false);

    private static TreeView CreateTreeNodeTryExample() => CreateTreeNodeRowsExample(populated: true);

    private static TreeView CreateTreeNodeRowsExample(bool populated)
    {
        var tree = new TreeView { Name = "PreviewTreeNode", Size = new(0, 105), HorizontalAlignment = Alignment.Stretch };
        var node = new TreeNode("Projects");
        if (populated)
        {
            node.Children.Add(new TreeNode("Archive"));
            node.Children.Add(new TreeNode("Current work"));
        }
        tree.Nodes.Add(node);
        return tree;
    }
}
