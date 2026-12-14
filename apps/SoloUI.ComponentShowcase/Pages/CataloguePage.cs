using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.ComponentShowcase.Pages;

internal sealed class CataloguePage : Panel
{
    private static readonly (int Key, string Name)[] _books = [(12, "Atlas"), (27, "Field Notes"), (42, "Night Sky")];
    private readonly NavigationHost<Route> _history;
    private readonly Label _status = new() { Dock = Edges.Bottom, Wrapping = TextWrapping.Wrap };

    internal CataloguePage()
    {
        Padding = new(16);
        _history = NavigationHost.FromFactory<Route>(CreatePage);
        _history.View.Dock = Edges.Fill;
        Controls = [_status, _history.View];
        _history.HistoryChanged += (_, _) =>
        {
            if (_history.CurrentPage?.Find<Button>("Back") is { } back) { back.Enabled = _history.CanGoBack; }
            if (_history.CurrentPage?.Find<Button>("Forward") is { } forward) { forward.Enabled = _history.CanGoForward; }
            return default;
        };
    }

    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        (Application.Current ?? Application.NotYetRunning)?.Dispatcher.Post(async () =>
        {
            if (Window == window && !IsDisposed && _history.CurrentPage is null)
            {
                await ShowOutcome(_history.NavigateAsync(default));
            }
        });
    }

    private Control CreatePage(Route route)
    {
        if (route.BookKey is not { } key)
        {
            return BookList();
        }

        int index = Array.FindIndex(_books, book => book.Key == key);
        if (index < 0)
        {
            throw new InvalidOperationException("That book is no longer in the catalogue.");
        }

        var book = _books[index];
        var next = _books[(index + 1) % _books.Length];
        return MakePage(book.Name, [
            new Label { Text = "Catalogue record " + book.Key },
            RouteLink("Open " + next.Name, next.Key),
        ]);
    }

    private StackPanel BookList()
    {
        var links = new ControlCollection();
        foreach (var (key, name) in _books) { links.Add(RouteLink(name, key)); }
        links.Add(LinkLabelPage.HelpLink(_status));
        return MakePage("Book catalogue", links);
    }

    private StackPanel MakePage(string title, ControlCollection items)
    {
        var page = new StackPanel { Spacing = 8, CrossAlignment = Alignment.Start };
        page.Controls.Add(new Label { Text = title, Name = "Heading", TabStop = true, Font = new("Inter", 20) });
        foreach (var item in items) { page.Controls.Add(item); }
        var back = new Button { Name = "Back", Text = "Back", Enabled = false, Style = ButtonStyle.Secondary };
        var forward = new Button { Name = "Forward", Text = "Forward", Enabled = false, Style = ButtonStyle.Secondary };
        back.Click += (_, _) => ShowOutcome(_history.GoBackAsync());
        forward.Click += (_, _) => ShowOutcome(_history.GoForwardAsync());
        page.Controls.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Controls = [back, forward] });
        return page;
    }

    private LinkLabel RouteLink(string caption, int key)
    {
        var link = new LinkLabel { Text = caption, Name = "Book" + key };
        link.Click += (_, _) => ShowOutcome(_history.NavigateAsync(new Route(key)));
        return link;
    }

    private async ValueTask ShowOutcome(ValueTask<Result<bool, Exception>> pending)
    {
        var result = await pending;
        if (!_status.IsDisposed && (!result.IsSuccess || result.Value))
        {
            _status.Text = result.IsSuccess ? string.Empty : result.Error.Message;
        }
    }

    private readonly record struct Route(int? BookKey);
}
