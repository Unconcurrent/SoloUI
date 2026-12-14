using SoloUI.Controls;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Panel[] CollectionTiles() =>
    [
        Tile("ListView · build queue", CommandsExample.CreateContent()),
        Tile("TableView · TableColumn", DataExample.CreateTable(320)),
        Tile("TreeView · TreeNode", TreeSpecimen()),
        Tile("VirtualListView · VirtualGridView", VirtualSpecimen()),
        Tile("Chart · line plot", new Chart
        {
            Plot = ChartPlot.IndexedLine(new double?[] { 1, 2, null, 4, 3 }, "Readings"),
        }),
        Tile("BarChart · category data", Frame(BarChartExample.CreateControls())),
    ];

    private static TreeView TreeSpecimen()
    {
        var tree = new TreeView { Name = "CatalogTree", Dock = Edges.Fill };
        var package = new TreeNode("Package artifacts");
        package.Children.Add(new TreeNode("Windows Setup") { Detail = "Signed installer" });
        package.Children.Add(new TreeNode("Portable ZIP") { Detail = "Portable build" });
        var docs = new TreeNode("Documentation");
        docs.Children.Add(new TreeNode("Release notes"));
        docs.Children.Add(new TreeNode("Handbook"));
        tree.Nodes.Add(package);
        tree.Nodes.Add(docs);
        return tree;
    }

    private static Panel VirtualSpecimen()
    {
        var source = ItemSource.FromItems(Enumerable.Range(1, 100_000), i => $"Record {i:N0}", i => i);
        var list = new VirtualListView
        {
            Name = "CatalogVirtualList",
            Items = source,
            Generator = MakeRow,
            ItemHeight = 24,
            Dock = Edges.Top,
            Size = new(0, 80),
        };
        var grid = new VirtualGridView
        {
            Name = "CatalogVirtualGrid",
            Items = source,
            Generator = MakeTile,
            ItemSize = new(102, 38),
            Dock = Edges.Fill,
        };
        var result = new Label { Name = "CatalogVirtualSelection", Text = "100,000 records in each view.", Dock = Edges.Top };
        void ReadSelection(ItemView view)
        {
            if (view.SelectedCount > 0)
                result.Text = $"Selected record {view.SelectedRanges[0].Start + 1:N0}";
        }
        list.SelectionChanged += (_, _) => { ReadSelection(list); return default; };
        grid.SelectionChanged += (_, _) => { ReadSelection(grid); return default; };
        return Frame(result, list, new Separator { Dock = Edges.Top }, grid);
    }

    private static Label MakeRow(VirtualItemBinding binding, Control? recycled)
    {
        var label = recycled as Label ?? new Label { Padding = new(5), VerticalAlignment = Alignment.Stretch };
        label.Text = $"Record {binding.Key:N0}";
        return label;
    }

    private static Label MakeTile(VirtualItemBinding binding, Control? recycled)
    {
        var label = recycled as Label ?? new Label
        {
            Padding = new(5),
            HorizontalAlignment = Alignment.Stretch,
            VerticalAlignment = Alignment.Stretch,
            BackColor = System.Drawing.Color.FromArgb(231, 238, 228),
        };
        label.Text = $"Record {binding.Key:N0}";
        return label;
    }
}
