using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

internal static class WebViewPage
{
    private static readonly Uri _example = new("https://example.com/");

    public static Control Create()
    {
        var page = new Panel { Padding = new(12) };
        var status = new Label { Text = "Opening the installed web engine…", Dock = Edges.Bottom, Padding = new(0, 8, 0, 0) };
        var address = new TextBox { Text = _example.AbsoluteUri, Size = new(230, 30) };
        var field = new TextBox { Text = "SoloUI editor", Dock = Edges.Top, Margin = new(0, 6, 0, 8) };

        var first = Browser("First view");
        var badge = first.RegisterResource(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            <svg xmlns="http://www.w3.org/2000/svg" width="28" height="22">
              <rect width="28" height="22" rx="5" fill="#165593"/><path d="M11 5L20 11L11 17Z" fill="white"/>
            </svg>
            """)), new("image/svg+xml"));
        WebViewResource? video = null;
        var second = Browser("Second view");
        var split = new SplitView { First = Scrolling(first), Second = second, Dock = Edges.Fill };
        var actions = new StackPanel { Dock = Edges.Top, Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Controls.Add(address);
        Action("Go", async () =>
        {
            if (Uri.TryCreate(address.Text, UriKind.Absolute, out var uri))
            {
                var loaded = await first.NavigateAsync(uri);
                if (!loaded.IsSuccess) { status.Text = loaded.Error.Message; }
            }
        });
        Action("Open video", async () =>
        {
            if (page.Window is not { } owner) { return; }
            var file = await OpenFileDialog.ShowAsync(owner, new() { Filters = [new("Video", "*.mp4", "*.webm")] });
            if (!file.IsSuccess) { return; }
            var type = Path.GetExtension(file.Value).Equals(".webm", StringComparison.OrdinalIgnoreCase) ? "video/webm" : "video/mp4";
            video?.Dispose();
            video = first.RegisterResource(() => new ValueTask<Stream>(File.OpenRead(file.Value)), new(type));
            await Report(first.LoadHtmlAsync($$"""
                <!doctype html><meta charset="utf-8"><title>Stream preview</title>
                <style>body {background:#182739;color:white;font:16px system-ui} img {vertical-align:middle}</style>
                <p><img src="{{badge.Url}}" alt=""> Stream preview</p>
                <video controls preload="metadata" style="width:100%;max-height:195px" src="{{video.Url}}"></video>
                """));
        });
        Action("Back", async () => { await Report(first.GoBackAsync()); });
        Action("Reload", async () => { await Report(first.ReloadAsync()); });
        Action("Open in browser", async () =>
        {
            if (Application.Current is { } application && Uri.TryCreate(address.Text, UriKind.Absolute, out var uri))
            {
                var result = await application.OpenUrlAsync(uri);
                if (!result.IsSuccess) { status.Text = result.Error.Message; }
            }
        });

        var viewActions = new StackPanel { Dock = Edges.Top, Orientation = Orientation.Horizontal, Spacing = 8 };
        Add(viewActions, "Hide or show", () => { first.Visible = !first.Visible; return default; });
        Add(viewActions, "Close or reopen second", () =>
        {
            if (split.Second is WebView old)
            {
                split.Second = null;
                old.Dispose();
            }
            else { split.Second = Browser("Second view"); }
            return default;
        });
        Add(viewActions, "Show modal", async () =>
        {
            if (page.Window is { } owner) { _ = await MessageDialog.ShowAsync(owner, "This dialog is owned by the sample window."); }
        });
        Add(viewActions, "Retry engine", () => { first.Retry(); return default; });

        page.Controls.Add(actions);
        page.Controls.Add(viewActions);
        page.Controls.Add(field);
        page.Controls.Add(status);
        page.Controls.Add(split);
        return page;

        void Action(string text, Func<ValueTask> run) => Add(actions, text, run);

        async ValueTask Report(ValueTask<Result<WebViewException>> pending)
        {
            var result = await pending;
            if (!result.IsSuccess) { status.Text = result.Error.Message; }
        }

        WebView Browser(string title)
        {
            var view = new WebView { DataMode = WebViewDataMode.Ephemeral };
            bool initialized = false;
            view.StatusChanged += async (_, value) =>
            {
                status.Text = view.Failure?.Message ?? title + " · " + value;
                if (value == WebViewStatus.Ready && !initialized)
                {
                    initialized = true;
                    await Report(view.LoadHtmlAsync(Document(title)));
                }
            };
            view.ResourceFailed += (_, failure) =>
            {
                status.Text = failure.Exception.Message;
                return default;
            };
            view.NavigationChanged += (_, navigation) =>
            {
                if (navigation.Failure is { } error) { status.Text = error.Message; }
                return default;
            };
            return view;
        }
    }

    private static void Add(StackPanel panel, string text, Func<ValueTask> run)
    {
        var button = new Button { Text = text, Style = ButtonStyle.Secondary };
        button.Click += (_, _) => run();
        panel.Controls.Add(button);
    }

    private static ScrollView Scrolling(WebView view)
    {
        view.Dock = Edges.Top;
        view.Size = new(320, 285);
        var stack = new Panel();
        stack.Controls.Add(view);
        stack.Controls.Add(new Label { Text = "Scroll to clip the browser view.", Dock = Edges.Top, Size = new(320, 350) });
        return new ScrollView { Content = stack };
    }

    private static string Document(string title) => $$"""
        <!doctype html><meta charset="utf-8"><title>{{title}}</title>
        <style>
          body { margin: 22px; background: #e2f1ff; color: #182739; font: 16px system-ui; }
          h2 { margin: 0 0 16px; font-size: 22px; }
          input, button { margin: 6px 6px 12px 0; font: inherit; }
        </style>
        <h2>{{title}}</h2>
        <label>Web editor <input id="note"></label>
        <button onclick="count.textContent = Number(count.textContent) + 1">Count</button>
        <output id="count">0</output>
        <p><button onclick="alert('Page dialog')">Web dialog</button>
        <a href="https://example.com/">Example link</a></p>
        <label>Choice <select><option>First</option><option disabled>Unavailable</option>
        <option>Second</option><option>Third</option></select></label>
        """;
}
