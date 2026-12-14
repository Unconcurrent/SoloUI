using SoloUI.Controls;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Panel[] ActionTiles() =>
    [
        Tile("Button · CheckBox · RadioButton · Toggle · ToggleButton", SwitchSpecimen()),
        Tile("SplitButton · PopupButton · Popup", PopupSpecimen()),
        Tile("MenuBar · Menu · MenuItem · ContextMenu", MenuSpecimen()),
        Tile("LinkLabel · BreadcrumbBar · BreadcrumbSegment", PathSpecimen()),
    ];

    private static StackPanel SwitchSpecimen()
    {
        var checkbox = new CheckBox { Text = "Include notes", IsChecked = true };
        var auto = new Toggle { Text = "Auto-save" };
        var pin = new ToggleButton { Name = "CatalogPin", Text = "Pin draft", Style = ButtonStyle.Secondary };
        var draft = new RadioButton { Text = "Draft", IsChecked = true };
        var final = new RadioButton { Text = "Final" };
        var send = new Button { Text = "Apply" };
        var status = new Label { Name = "CatalogChoiceEcho", Text = "Draft, with notes" };
        void Refresh() => status.Text = (final.IsChecked ? "Final" : "Draft") +
            (checkbox.IsChecked == true ? ", with notes" : ", no notes") +
            (auto.IsOn ? ", auto-save on" : "") + (pin.Checked ? ", pinned" : "");
        checkbox.CheckedChanged += (_, _) => { Refresh(); return default; };
        auto.IsOnChanged += (_, _) => { Refresh(); return default; };
        pin.CheckedChanged += (_, _) => { Refresh(); return default; };
        draft.CheckedChanged += (_, _) => { Refresh(); return default; };
        final.CheckedChanged += (_, _) => { Refresh(); return default; };
        send.Click += (_, _) => { Refresh(); status.Text = "Applied: " + status.Text; return default; };
        return Column(Row(checkbox, auto), Row(draft, final), Row(pin, send), status);
    }

    private static StackPanel PopupSpecimen()
    {
        var status = new Label { Name = "CatalogPopupResult", Text = "No export yet." };
        var text = new MenuItem("Export text");
        var markup = new MenuItem("Export Markdown");
        text.Click += (_, _) => { status.Text = "Plain-text export selected"; return default; };
        markup.Click += (_, _) => { status.Text = "Markdown export selected"; return default; };
        var export = new SplitButton
        {
            Name = "CatalogSplitButton",
            Text = "Export",
            Menu = new Menu { Controls = [text, markup] },
        };
        export.Click += (_, _) => { status.Text = "Default export selected"; return default; };
        var close = new Button { Text = "Apply scope" };
        var scope = new CheckBox { Text = "Current draft only", IsChecked = true };
        var popup = new Popup
        {
            Size = new(208, 88),
            Controls = [new StackPanel { Dock = Edges.Fill, Padding = new(8), Spacing = 4, Controls = [scope, close] }],
        };
        close.Click += (_, _) =>
        {
            status.Text = scope.IsChecked == true ? "Current draft selected" : "All drafts selected";
            popup.Close();
            return default;
        };
        var options = new PopupButton { Name = "CatalogPopupButton", Text = "Scope", Popup = popup };
        return Column(Row(export, options), status);
    }

    private static StackPanel MenuSpecimen()
    {
        var status = new Label { Name = "CatalogMenuResult", Text = "Open File or right-click the draft." };
        var ready = new MenuItem("Mark ready");
        var rename = new MenuItem("Rename draft");
        var fileRename = new MenuItem("Rename draft");
        ready.Click += (_, _) => { status.Text = "Draft marked ready"; return default; };
        rename.Click += (_, _) => { status.Text = "Draft renamed"; return default; };
        fileRename.Click += (_, _) => { status.Text = "Draft renamed"; return default; };
        var draft = new Button
        {
            Name = "CatalogContextOwner",
            Text = "Release draft",
            Style = ButtonStyle.Secondary,
            ContextMenu = new ContextMenu { Controls = [rename] },
        };
        return Column(new MenuBar { Controls = [new MenuItem("File") { Submenu = new Menu { Controls = [ready, fileRename] } }] },
            draft, status);
    }

    private static StackPanel PathSpecimen()
    {
        var choice = new Label { Name = "CatalogPathResult", Text = "Location: Package" };
        var path = new BreadcrumbBar
        {
            Name = "CatalogBreadcrumb",
            Segments = [new("all", "Releases"), new("current", "1.2"), new("detail", "Package")],
        };
        path.SegmentInvoked += (_, args) =>
        {
            choice.Text = "Location: " + args.Segment.Text;
            return default;
        };
        var handbook = new LinkLabel { Text = "Read the handbook", LinkUri = new Uri(HelpAddress()) };
        handbook.Click += async (_, _) =>
        {
            if (Application.Current is not { } app) return;
            var opened = await app.OpenUrlAsync(handbook.LinkUri);
            if (!opened.IsSuccess) choice.Text = opened.Error.Message;
        };
        return Column(path, choice, handbook);
    }
}
