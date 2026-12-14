using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

static class LayoutExample
{
    private const string _notes =
        "Release 1.2\n\nPackaging is ready.\nUpdate the installation guide.";
    private const string _checks =
        "Release checklist\n\n[x] Build the package\n[x] Run the tests\n[ ] Write release notes";

    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var run = app.Run(window);
        if (!run.IsSuccess) throw run.Error;
    }

    public static Window Create(int width = 430) => new()
    {
        Title = "Release notes",
        Size = new(width, 360),
        Padding = new(12),
        Controls = [.. CreateControls()],
    };

    internal static Control[] CreateControls()
    {
        var editor = new TextArea
        {
            Name = "Draft",
            Text = _notes,
            ShowLineNumbers = true,
            Dock = Edges.Fill,
        };
        var status = new Label
        {
            Name = "DocumentStatus",
            Text = "Release notes",
            Dock = Edges.Top,
            Padding = new(0, 0, 0, 8),
        };
        var notes = new Button
        { Name = "NotesTool", Text = "Notes", Icon = Lucide.Get("file-text"), Style = ButtonStyle.Secondary };
        var checks = new Button
        { Name = "ChecksTool", Text = "Checks", Icon = Lucide.Get("check"), Style = ButtonStyle.Secondary };
        var reset = new Button
        { Name = "ResetTool", Text = "Reset", Icon = Lucide.Get("rotate-ccw"), Style = ButtonStyle.Secondary };
        notes.Click += (_, _) => Show(_notes, "Release notes");
        checks.Click += (_, _) => Show(_checks, "Release checklist");
        reset.Click += (_, _) => Show(_notes, "Release notes restored");
        var tools = new StackPanel
        {
            Dock = Edges.Left,
            Size = new(104, 0),
            Padding = new(0, 0, 12, 0),
            Spacing = 8,
            Controls = [notes, checks, reset],
        };
        var draft = new Panel
        {
            Dock = Edges.Fill,
            Controls = [status, editor],
        };
        var body = new Panel
        {
            Dock = Edges.Fill,
            Controls = [tools, draft],
        };
        var stages = new Grid
        {
            Name = "ReleaseStages",
            Columns = 3,
            HorizontalAlignment = Alignment.Stretch,
            Controls =
            [
                Stage("Build", true),
                Stage("Test", true),
                Stage("Package", false),
            ],
        };
        var mode = new ComboBox
        {
            Name = "StageColumns",
            Items = ["One column", "Two columns", "Three columns"],
            SelectedIndex = 2,
            Size = new(145, 0),
        };
        mode.SelectionChanged += (_, _) =>
        {
            stages.Columns = Math.Max(1, mode.SelectedIndex + 1);
            return default;
        };
        var reflow = new StackPanel
        {
            Name = "ReleaseReflow",
            Dock = Edges.Top,
            Spacing = 7,
            Margin = new(0, 0, 0, 10),
            Controls = [new StackPanel { Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center, Spacing = 8,
                Controls = [new Label { Text = "Release steps" }, mode] }, stages],
        };
        return [reflow, body];

        System.Threading.Tasks.ValueTask Show(string text, string caption)
        {
            editor.Text = text;
            status.Text = caption;
            return default;
        }
    }

    private static GridCell<CheckBox> Stage(string title, bool ready) => new()
    {
        Content = new CheckBox
        {
            Text = title,
            IsChecked = ready,
            Margin = new(0, 0, 5, 3),
            HorizontalAlignment = Alignment.Stretch,
        },
    };
}
