using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static TreeView CreateTreeViewExample() => new()
    {
        Name = "PreviewTreeView",
        Size = new(0, 116),
        HorizontalAlignment = Alignment.Stretch,
        BackColor = _emptyContainerPreviewBackground,
    };

    private static TreeView CreateTreeViewTryExample()
    {
        var tree = new TreeView { Name = "PreviewTreeView", Size = new(0, 116), HorizontalAlignment = Alignment.Stretch };
        var node = new TreeNode("Documents");
        node.Children.Add(new TreeNode("Notes"));
        node.Children.Add(new TreeNode("Plans"));
        tree.Nodes.Add(node);
        tree.Nodes.Add(new TreeNode("Shared"));
        return tree;
    }

    private static Func<Control>? ReadCollectionToolboxTry(DesignTable table)
    {
        if (ReferenceEquals(table, TreeNode.DesignInfo)) { return CreateTreeNodeTryExample; }
        if (ReferenceEquals(table, TreeView.DesignInfo)) { return CreateTreeViewTryExample; }
        if (ReferenceEquals(table, ListView.DesignInfo)) { return CreateListTryExample; }
        if (ReferenceEquals(table, VirtualListView.DesignInfo)) { return CreateVirtualListTryExample; }
        if (ReferenceEquals(table, TableView.DesignInfo)) { return CreateTableTryExample; }
        if (ReferenceEquals(table, Chart.DesignInfo)) { return CreateChartTryExample; }
        return ReferenceEquals(table, VirtualGridView.DesignInfo) ? CreateVirtualGridTryExample : null;
    }

    private static ListView CreateListExample() => new()
    {
        Name = "PreviewListView",
        Size = new(144, 104),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static VirtualListView CreateVirtualListExample() => new()
    {
        Name = "PreviewVirtualListView",
        Size = new(144, 104),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static VirtualGridView CreateVirtualGridExample() => new()
    {
        Name = "PreviewVirtualGridView",
        Size = new(144, 104),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static ListView CreateListTryExample() => new()
    {
        Name = "PreviewListView",
        Size = new(0, 114),
        HorizontalAlignment = Alignment.Stretch,
        Items = new PreviewNames(),
        SelectionMode = SelectionMode.Multiple,
    };

    private static VirtualListView CreateVirtualListTryExample() => new()
    {
        Name = "PreviewVirtualListView",
        Size = new(0, 114),
        HorizontalAlignment = Alignment.Stretch,
        Items = new PreviewNames(),
        ItemHeight = 30,
        Generator = BuildPreviewRow,
    };

    private static VirtualGridView CreateVirtualGridTryExample() => new()
    {
        Name = "PreviewVirtualGridView",
        Size = new(0, 115),
        HorizontalAlignment = Alignment.Stretch,
        Items = new PreviewNames(),
        ItemSize = new(84, 48),
        Generator = BuildPreviewTile,
    };

    // A Try visit owns fresh controls even when the viewport offers a previously attached item for reuse.
    private static Label BuildPreviewRow(VirtualItemBinding item, Control? _) =>
        new() { Padding = new Thickness(5), Text = item.Source.GetText(item.Index) };

    private static Panel BuildPreviewTile(VirtualItemBinding item, Control? _) => new()
    {
        UseThemeBackground = true,
        Padding = new Thickness(6),
        Controls = [new Label { Dock = Edges.Fill, Text = item.Source.GetText(item.Index) }],
    };

    private sealed class PreviewNames : ItemSource
    {
        private static readonly string[] _names = ["Birch", "Cedar", "Elm", "Maple", "Oak", "Pine", "Spruce", "Willow"];

        public override int Count => _names.Length;
        public override bool HasKeys => true;
        public override long GetKey(int index) => index;
        public override int IndexOfKey(long key) => key >= 0 && key < Count ? (int)key : -1;
        public override string GetText(int index) => _names[index];
    }

    private static TableView CreateTableExample() => new()
    {
        Name = "PreviewTableView",
        Size = new(220, 116),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static TableView CreateTableTryExample() => BuildPreviewTable("PreviewTableView");

    private static TableView CreateColumnExample() => BuildPreviewTable("PreviewTableColumn");

    private static TableView BuildPreviewTable(string name) => new()
    {
        Name = name,
        Size = new(0, 116),
        HorizontalAlignment = Alignment.Stretch,
        Items = new PreviewTableRows(),
        Columns =
        [
            new TableColumn("Item") { Width = 91, Sortable = true },
            new TableColumn("Stock") { Width = 70, Sortable = true },
        ],
    };

    private sealed class PreviewTableRows : TableSource
    {
        private readonly (string Name, string Stock)[] _rows = [("Cedar", "18"), ("Birch", "12"), ("Maple", "24")];

        public override int Count => _rows.Length;
        public override string GetCell(int row, int column) => Read(_rows[row], column);

        public override ValueTask SortAsync(int column, SortDirection direction)
        {
            Array.Sort(_rows, (left, right) => StringComparer.Ordinal.Compare(Read(left, column), Read(right, column)));
            if (direction == SortDirection.Descending) { Array.Reverse(_rows); }
            NotifyReset();
            return default;
        }

        private static string Read((string Name, string Stock) row, int column) => column == 0 ? row.Name : row.Stock;
    }

    private static Chart CreateChartExample() => new() { Name = "PreviewChart", Size = new(220, 144) };

    private static Chart CreateChartTryExample() => new()
    {
        Name = "PreviewChart",
        Size = new(0, 162),
        HorizontalAlignment = Alignment.Stretch,
        Options = new() { InteractiveLegend = true },
        Plot = ChartPlot.Cartesian(ChartDomain.Numeric(),
        [
            new("drafts", "Drafts", ChartSeriesKind.Line,
                [new("one", new ChartCoordinate(1), 2), new("two", new ChartCoordinate(2), 4), new("three", new ChartCoordinate(3), 3)],
                new() { Marker = ChartMarker.Circle }),
            new("reviews", "Reviews", ChartSeriesKind.Line,
                [new("one", new ChartCoordinate(1), 1), new("two", new ChartCoordinate(2), 2), new("three", new ChartCoordinate(3), 4)],
                new() { Marker = ChartMarker.Circle }),
        ]),
    };
}
