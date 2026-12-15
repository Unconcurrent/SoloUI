namespace PackageConsumer;

internal static class RecordsDemo
{
    internal static int Run()
    {
        using var app = new Application();
        List<User> users = [new(10, "Ana", true), new(2, "Mihai", false)];
        var data = TableSource.FromItems(users, columns =>
        [
            columns.Column("ID", user => user.Id, sortable: true),
            columns.Column("Name", user => user.Name, sortable: true),
            columns.Column("Active", user => user.Active, sortable: false),
        ]);
        var table = new TableView { Dock = Edges.Fill, Items = data, Columns = data.Columns };
        var replace = new Button { Dock = Edges.Top, Text = "Replace users" };
        replace.Click += (_, _) =>
        {
            data.ReplaceItems(new HashSet<User> { users[0], new(3, "Elena", true) });
            return default;
        };
        using var window = new Window
        {
            Title = "Users",
            Icon = OrderEditor.Mark,
            Size = new(440, 260),
            Controls = [replace, table],
        };
        var result = app.Run(window);
        if (!result.IsSuccess) { Console.Error.WriteLine(result.Error.Message); }
        return result.IsSuccess ? 0 : 1;
    }

    private sealed record User(long Id, string Name, bool Active);
}
