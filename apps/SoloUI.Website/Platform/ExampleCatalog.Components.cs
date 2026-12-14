using System.Drawing;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Website;

internal sealed partial record CatalogGeometry(int Gap, int Heading, int Inset, int[][] Narrow, int[][] Wide);

internal static partial class ExampleCatalog
{
    internal static void ConfigureComponents(Window window, int columns)
    {
        if (window is ComponentsWindow components) { components.Configure(columns); }
    }

    internal static Window Components(float width, float height, CatalogGeometry geometry, int columns) =>
        new ComponentsWindow(width, height, geometry, columns);

    private sealed class ComponentsWindow : Window
    {
        private readonly ComponentGroup[] _groups;
        private readonly CatalogGeometry _geometry;
        private int _columns;

        internal ComponentsWindow(float width, float height, CatalogGeometry geometry, int columns)
        {
            _geometry = geometry;
            _groups =
            [
                new("Arrange a window", geometry.Heading, LayoutTiles()),
                new("Edit values", geometry.Heading, EditorTiles()),
                new("Commands and navigation", geometry.Heading, ActionTiles()),
                new("Browse records", geometry.Heading, CollectionTiles()),
                new("Draw and embed", geometry.Heading, MediaTiles()),
            ];
            Title = "SoloUI Components";
            Padding = new(geometry.Inset);
            var content = new StackPanel
            {
                Dock = Edges.Fill,
                Spacing = geometry.Gap,
                Controls = [.. _groups],
            };
            Controls.Add(content);
            Configure(columns);
            Size = new(width, height);
        }

        internal void Configure(int columns)
        {
            if (_columns == columns) return;
            var rows = columns == 2 ? _geometry.Wide : _geometry.Narrow;
            if (rows.Length != _groups.Length) throw new ArgumentException("The catalog layout does not match its groups.");
            for (int i = 0; i < _groups.Length; i++) { _groups[i].Configure(columns, rows[i]); }
            _columns = columns;
        }
    }

    private sealed class ComponentGroup : StackPanel
    {
        private readonly Grid _grid;
        internal ComponentGroup(string heading, int headingHeight, Panel[] tiles)
        {
            _grid = new Grid
            {
                HorizontalAlignment = Alignment.Stretch,
                Controls = [.. tiles],
            };
            HorizontalAlignment = Alignment.Stretch;
            Spacing = 0;
            Controls =
            [
                new Label { Text = heading, Size = new(0, headingHeight), Font = new Font("Inter", 19, 600) },
                _grid,
            ];
        }

        internal void Configure(int columns, int[] tracks)
        {
            if (tracks.Length != (_grid.Controls.Count + columns - 1) / columns)
            {
                throw new ArgumentException("The catalog layout does not match its specimens.");
            }
            _grid.Columns = columns;
            _grid.RowHeights = tracks.Select(static height => GridLength.Fixed(height)).ToArray();
        }
    }

    private static Panel Tile(string name, Control body)
    {
        body.Dock = Edges.Fill;
        return new Panel
        {
            Name = "Specimen" + name.Replace(" ", "", StringComparison.Ordinal),
            HorizontalAlignment = Alignment.Stretch,
            VerticalAlignment = Alignment.Stretch,
            Margin = new(0, 0, 8, 8),
            Padding = new(10),
            BackColor = Color.FromArgb(248, 245, 238),
            Controls =
            [
                new Label
                {
                    Text = name, Dock = Edges.Top, Margin = new(0, 0, 0, 7),
                    Font = new Font("Inter", 12, 600), Wrapping = TextWrapping.Wrap,
                },
                body,
            ],
        };
    }

    private static Panel Frame(params Control[] controls) => new() { Controls = [.. controls] };

    private static StackPanel Column(params Control[] controls) => new()
    {
        HorizontalAlignment = Alignment.Stretch,
        Spacing = 6,
        Controls = [.. controls],
    };
}
