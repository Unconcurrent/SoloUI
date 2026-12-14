using System.Drawing;
using System.Runtime.InteropServices.JavaScript;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static partial Window Article(string key, int width) => key switch
    {
        "runtime" => Runtime(width),
        "actions-and-choices" => Choices(width),
        "editing" => Editing(width),
        "display" => Stack(width, 126, new Label { Text = "Preparing files" },
            new ProgressBar { Value = .4, Size = new(250, 5) }, new StatusBar
            {
                Controls =
            [new StatusBarSegment { Text = "Ready", HorizontalAlignment = Alignment.Stretch },
             new StatusBarSegment { Text = "Online" }]
            }),
        "label" => Stack(width, 104, new Label
        {
            Text = "Choose an album to see its tracks.",
            Wrapping = TextWrapping.Wrap,
            Size = new(140, 0),
            Padding = new(8),
            BackColor = Color.FromArgb(237, 243, 251)
        }),
        "checkbox" => Stack(width, 105, Row(
            new CheckBox
            {
                Text = "Like",
                IsChecked = true,
                CheckedIcon = Lucide.Get("heart"),
                CheckedIconColor = Color.FromArgb(181, 45, 87)
            },
            new CheckBox { Text = "Like", UncheckedIcon = Lucide.Get("heart") })),
        "tabview" => Stack(width, 158, new TabView
        {
            HorizontalAlignment = Alignment.Stretch,
            Size = new(0, 102),
            Pages =
            [new TabPage { Text = "Draft", Content = new Label { Text = "Release notes" } },
             new TabPage { Text = "Edited", Icon = Lucide.Get("file-pen"), CanClose = true,
                 Content = new Label { Text = "Changes ready for review" } },
             new TabPage { Text = "Archive", Content = new Label { Text = "Previous releases" } }]
        }),
        "chart" => Stack(width, 218, new Chart
        {
            Plot = ChartPlot.IndexedLine(new double?[] { 1, 2, null, 4, 3 }, "Readings"),
            HorizontalAlignment = Alignment.Stretch,
            Size = new(0, 178)
        }),
        "button" => Buttons(width),
        "menus" => Menus(width),
        "dialogs" => Dialogs(width),
        "media" => Media(width),
        "audio" => Audio(width),
        "terminal-control" => Terminal(width),
        "web-view" => Web(width),
        _ => throw new ArgumentException("Unknown example.", nameof(key)),
    };

    private static Window Runtime(int width)
    {
        var status = new Label();
        var help = new LinkLabel { Text = "Open help", ShowNewWindowIndicator = true };
        help.Click += async (_, _) =>
        {
            if (Application.Current is not { } app) { return; }
            var result = await app.OpenUrlAsync(new Uri(HelpAddress()));
            status.Text = result.IsSuccess ? "The system accepted the request." : result.Error.Message;
        };
        return Stack(width, 133, new Label { Text = "Three documents available." }, help, status);
    }

    [JSImport("helpAddress", "soloui-website")]
    private static partial string HelpAddress();

    private static Window Choices(int width)
    {
        var caption = new Label { Text = "Release options" };
        var date = new ComboBox { Items = ["Today", "Tomorrow"], SelectedIndex = 0 };
        var play = new Button { Text = "Play", Icon = Lucide.Get("play") };
        var notify = new CheckBox { Text = "Notify team", IsChecked = true };
        play.Click += (_, _) =>
        {
            caption.Text = "Playing " + (date.SelectedIndex == 0 ? "today" : "tomorrow") +
                (notify.IsChecked == true ? " with team notification" : " without notification");
            return default;
        };
        return Stack(width, 145, caption, Row(play, date, notify));
    }

    private static Window Editing(int width)
    {
        var document = new TextDocument("Order notes\nCheck the delivery address.");
        float field = Math.Min(205, Math.Max(1, (width - 57) / 2f));
        return Stack(width, 160, Row(
            new StackPanel
            {
                Spacing = 5,
                Controls = [new Label { Text = "Draft" },
                new TextArea(document) { VisibleLines = 3, ShowLineNumbers = true, Size = new(field, 0) }]
            },
            new StackPanel
            {
                Spacing = 5,
                Controls = [new Label { Text = "Read-only view" },
                new TextArea(document) { VisibleLines = 3, ReadOnly = true, Size = new(field, 0) }]
            }));
    }

    private static Window Stack(int width, int height, params Control[] parts) => new()
    {
        Size = new(width, height),
        Padding = new(18),
        Theme = Theme.White,
        Controls = [new StackPanel { Dock = Edges.Fill, Spacing = 11, Controls = [.. parts] }],
    };

    private static StackPanel Row(params Control[] parts) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 13,
        Controls = [.. parts],
    };
}
