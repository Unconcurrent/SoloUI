using SoloUI;
using SoloUI.Controls;

static class CommandsExample
{
    [STAThread]
    public static void Main()
    {
        using var app = new Application();
        using var window = Create();
        var run = app.Run(window);
        if (!run.IsSuccess) throw run.Error;
    }

    public static Window Create(int width = 399) => new()
    {
        Title = "Build queue",
        Size = new(width, 183),
        Padding = new(18),
        Controls = [CreateContent()],
    };

    internal static Control CreateContent()
    {
        var jobs = new List<int> { 1, 2 };
        var source = ItemSource.FromItems(
            jobs, n => $"Build {n}", n => n);
        var list = new ListView
        {
            Items = source,
            Size = new(0, 88),
            HorizontalAlignment =
                Alignment.Stretch,
        };
        var queue = new Button
        { Text = "Queue build" };
        var clear = ClearButton();
        var count = new Label
        {
            Name = "QueueCount",
            Text = "2 builds in queue",
        };
        int next = 3;
        queue.Click += (_, _) => Enqueue();
        clear.Click += (_, _) => Clear();

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Controls = [queue, clear],
        };
        return new StackPanel
        {
            Dock = Edges.Fill,
            Spacing = 10,
            Controls = [actions, count, list],
        };

        ValueTask Enqueue()
        {
            jobs.Add(next++);
            Publish();
            list.Select(jobs.Count - 1);
            return default;
        }

        ValueTask Clear()
        {
            jobs.Clear();
            Publish();
            return default;
        }

        void Publish()
        {
            source.ReplaceItems(jobs);
            count.Text = jobs.Count == 1 ? "1 build in queue" : FormattableString.Invariant($"{jobs.Count} builds in queue");
        }
    }

    static Button ClearButton() => new() { Text = "Clear", Style = ButtonStyle.Secondary };
}
