using SoloUI.Controls;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Panel[] LayoutTiles() =>
    [
        Tile("Panel · StackPanel · Grid · GridCell", Frame(LayoutExample.CreateControls())),
        Tile("GroupBox · SplitView · Separator", SplitSpecimen()),
        Tile("ScrollView · ScrollViewport · ScrollBar", ScrollSpecimen()),
        Tile("TabView · TabPage", TabsSpecimen()),
        Tile("Toolbar · Spacer · StatusBar · StatusBarSegment", ToolbarSpecimen()),
        Tile("Window · TitleBar · Dialog", DialogSpecimen()),
    ];

    private static Panel SplitSpecimen()
    {
        var measure = new Label { Name = "SplitMeasure", Dock = Edges.Top, Margin = new(0, 0, 0, 6) };
        var split = new SplitView
        {
            Name = "CatalogSplit",
            Dock = Edges.Fill,
            SplitterPosition = 115,
            First = SplitGroup("Before", "Draft", "Review"),
            Second = SplitGroup("After", "Ready", "Ship"),
        };
        split.SplitterPositionChanged += (_, _) =>
        {
            measure.Text = $"First pane: {split.SplitterPosition:0} px";
            return default;
        };
        measure.Text = "Drag the divider to share space.";
        return Frame(measure, split);
    }

    private static GroupBox SplitGroup(string title, string top, string bottom) => new()
    {
        Text = title,
        Content = Column(new Label { Text = top }, new Separator(), new Label { Text = bottom }),
    };

    private static Panel ScrollSpecimen()
    {
        var scroll = new ScrollView
        {
            Name = "CatalogScrollView",
            Dock = Edges.Top,
            Size = new(0, 84),
            HorizontalScroll = ScrollMode.Disabled,
            Content = Column([.. Enumerable.Range(1, 12).Select(i => new Label { Text = $"Revision {i:00}" })]),
        };
        var viewport = new ScrollViewport
        {
            Name = "CatalogScrollViewport",
            Size = new(180, 28),
            ContentExtent = new(355, 24),
            Content = new Label { Text = "Start                             Middle                              End" },
        };
        var bar = new ScrollBar
        {
            Name = "CatalogScrollBar",
            Dock = Edges.Top,
            Orientation = Orientation.Horizontal,
            Maximum = 180,
            Value = 0,
            ViewportSize = 100,
            SmallChange = 10,
        };
        bar.ValueChanged += (_, _) => { viewport.ScrollOffset = new(bar.Value, 0); return default; };
        var clipped = new Panel { Dock = Edges.Top, Size = new(0, 28), Controls = [viewport] };
        return Frame(scroll, new Label
        {
            Text = "Drag to move the separate viewport.",
            Dock = Edges.Top,
            Margin = new(0, 3, 0, 3),
        }, clipped, bar);
    }

    private static Panel TabsSpecimen()
    {
        var tabs = new TabView
        {
            Name = "CatalogTabs",
            Pages =
            [
                new TabPage { Text = "Summary", Content = new Label { Text = "Three changes ready." } },
                new TabPage { Text = "History", CanClose = true, Content = new Label { Text = "Review started at 09:20." } },
            ],
        };
        var add = new Button { Text = "Restore history", Dock = Edges.Bottom, Style = ButtonStyle.Secondary };
        add.Click += (_, _) =>
        {
            if (tabs.Pages.Count == 1)
                tabs.Pages.Add(new TabPage
                {
                    Text = "History",
                    CanClose = true,
                    Content = new Label { Text = "Review started at 09:20." },
                });
            tabs.SelectedIndex = 1;
            return default;
        };
        tabs.Dock = Edges.Fill;
        return Frame(add, tabs);
    }

    private static StackPanel ToolbarSpecimen()
    {
        var mode = new StatusBarSegment { Name = "CatalogStatusSegment", Text = "Ready" };
        var preview = new Button { Text = "Preview", Style = ButtonStyle.Secondary };
        var submit = new Button { Text = "Submit" };
        preview.Click += (_, _) => { mode.Text = "Preview open"; return default; };
        submit.Click += (_, _) => { mode.Text = "Submitted"; return default; };
        return Column(new Toolbar { HorizontalAlignment = Alignment.Stretch, Controls = [preview, new Toolbar.Spacer(), submit] },
            new StatusBar { HorizontalAlignment = Alignment.Stretch, Controls = [mode, new StatusBarSegment { Text = "Local draft" }] });
    }

    private static StackPanel DialogSpecimen()
    {
        var result = new Label { Name = "CatalogDialogResult", Text = "No decision yet." };
        var open = new Button { Name = "OpenCatalogDialog", Text = "Open review window" };
        open.Click += async (_, _) =>
        {
            if (open.Window is not { } owner) return;
            var accept = new Button { Text = "Approve" };
            var cancel = new Button { Text = "Cancel", Style = ButtonStyle.Secondary };
            using var dialog = new Dialog
            {
                Title = "Review draft",
                MinimumSize = new(260, 136),
                Size = new(288, 145),
                Padding = new(12),
                Theme = Theme.White,
                DefaultButton = accept,
                CancelButton = cancel,
                Controls = [Column(new Label { Text = "Approve the local draft?" }, Row(accept, cancel))],
            };
            accept.Click += (_, _) => { dialog.DialogResult = DialogResult.OK; return default; };
            var answer = await dialog.ShowDialogAsync(owner);
            result.Text = answer.IsSuccess ? $"Response: {answer.Value}" : answer.Error.Message;
        };
        var notes = new Button { Name = "OpenCatalogNote", Text = "New note", Style = ButtonStyle.Secondary };
        int next = 0;
        notes.Click += (_, _) =>
        {
            if (notes.Window is not { } owner) { return default; }
            var note = new Window
            {
                Title = $"Note {++next}",
                Size = new(290, 180),
                MinimumSize = new(202, 96),
                Padding = new(10),
                Theme = Theme.White,
                Controls = [new TextArea { Dock = Edges.Fill, Text = "Draft a note here." }],
            };
            var shown = note.Show(owner);
            if (!shown.IsSuccess) { result.Text = shown.Error.Message; note.Dispose(); }
            return default;
        };
        return Column(Row(open, notes), result);
    }
}
