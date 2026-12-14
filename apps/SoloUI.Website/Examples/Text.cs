using SoloUI;
using SoloUI.Controls;

static class TextExample
{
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
        Title = "Release draft",
        Size = new(width, 175),
        Padding = new(18),
        Controls = [CreateContent()],
    };

    internal static Control CreateContent()
    {
        const string draft = "Release notes\n\n" +
            "Added a Windows build.\nUpdated the installation guide.";
        var editor = new TextArea
        {
            Text = draft,
            VisibleLines = 4,
            HorizontalAlignment = Alignment.Stretch,
        };
        var reset = new Button { Text = "Reset draft", Style = ButtonStyle.Secondary };
        var count = new Label { Name = "DraftLineCount" };
        RefreshCount();
        editor.TextChanged += (_, _) => { RefreshCount(); return default; };
        reset.Click += (_, _) =>
        {
            editor.Text = draft;
            return default;
        };

        return new StackPanel
        {
            Dock = Edges.Fill,
            Spacing = 10,
            Controls =
            [editor, new StackPanel { Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center, Spacing = 10,
                Controls = [reset, count] }],
        };

        void RefreshCount()
        {
            int lines = 1 + editor.Text.AsSpan().Count('\n');
            count.Text = lines == 1 ? "1 line" : FormattableString.Invariant($"{lines} lines");
        }
    }
}
