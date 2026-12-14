using SoloUI;
using SoloUI.Controls;

static class Program
{
    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var result = app.Run(window);
        if (!result.IsSuccess)
        {
            throw result.Error;
        }
    }

    public static Window Create()
    {
        var status = new Label
        {
            Text = "Ready to build.",
        };
        var button = new Button
        {
            Text = "Build",
        };
        button.Click += (_, _) =>
        {
            status.Text = "Build queued.";
            return default;
        };

        return new Window
        {
            Title = "First window",
            Size = new(330, 158),
            Padding = new(20),
            Controls = [new StackPanel
            {
                Dock = Edges.Fill,
                Spacing = 14,
                Controls = [status, button],
            }],
        };
    }
}
