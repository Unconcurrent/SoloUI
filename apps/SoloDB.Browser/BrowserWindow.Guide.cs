using SoloUI;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private MenuItem BuildHelpMenu()
    {
        const string library = "https://github.com/Unconcurrent/SoloDB/blob/master/";
        MenuItem Online(string title, string url) => Command(title, async () =>
        {
            var result = await Application.Current!.OpenUrlAsync(new Uri(url));
            if (!result.IsSuccess) SetStatus($"Could not open {url}  {result.Error.Message}");
        });
        MenuItem Guide(string title, string slug) => Online(title, library + "docs/" + slug + ".md");

        var help = Group("&Help",
            Command("SoloDB Browser &README", ReadBrowserGuide, shortcut: new(Key.F1, KeyModifiers.None)),
            Online("Browser &installation and updates", "https://solodb.org/solodb-browser.html#install"),
            new Separator(),
            Online("SoloDB &documentation", "https://solodb.org/docs.html"),
            Online("SoloDB library README", library + "README.md"),
            Group("SoloDB &guides",
                Guide("Direct SQL connections", "native-sql"),
                Guide("Full-text search", "full-text-search"),
                Guide("Dates and durations", "temporal-queries"),
                Guide("Filesystem references", "filesystem-references"),
                Guide("Filesystem events", "filesystem-events"),
                new Separator(),
                Guide("Recorded collection types", "collection-type-information"),
                Guide("Generated metadata", "generated-metadata"),
                Guide("Custom SQLite storage", "custom-storage"),
                Guide("Internal storage layout", "storage-layout"),
                Guide("Stored numerical strings", "stored-numeric"),
                Guide("Decimal and BigInteger migration", "numeric-migration")),
            Online("SoloDB &changelog", library + "CHANGELOG.md"),
            Online("SQLite language reference", "https://www.sqlite.org/lang.html"));
        if (!OperatingSystem.IsMacOS())
        {
            help.Submenu!.Controls.Add(new Separator());
            help.Submenu.Controls.Add(Command("&About SoloDB Browser", ShowAbout));
        }
        return help;
    }

    private async Task ReadBrowserGuide()
    {
        using var source = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Browser.Readme")!);
        string document = (await source.ReadToEndAsync()).ReplaceLineEndings("\n");
        string[] sections = document.Split("\n## ", StringSplitOptions.None);
        var topics = new ComboBox
        {
            Dock = Edges.Left,
            Size = new(396, 30),
            Items = ["Complete README", .. sections.Skip(1).Select(section => section.Split('\n', 2)[0])],
            SelectedIndex = 0
        };
        var heading = Heading("SoloDB Browser    " + ReleaseVersion);
        heading.Font = new("JetBrains Mono", 18, 600);
        heading.Size = new(0, 36);
        var content = Area(true);
        content.Name = "Browser documentation";
        content.WordWrap = true;
        content.Padding = new(12);
        content.Text = ReadingText(document);
        topics.SelectionChanged += (_, _) =>
        {
            content.Text = ReadingText(topics.SelectedIndex > 0 ? sections[topics.SelectedIndex] : document);
            return default;
        };
        using var dialog = new Dialog
        {
            Title = "SoloDB Browser README",
            Size = new(820, 540),
            MinimumSize = new(700, 360)
        };
        var close = new Button { Text = "Close", Size = new(90, 30), Dock = Edges.Right };
        close.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        dialog.CancelButton = close;
        var online = ActionButton("View on GitHub", 150, async () =>
        {
            var result = await Application.Current!.OpenUrlAsync(
                new Uri("https://github.com/Unconcurrent/SoloUI/blob/master/apps/SoloDB.Browser/README.md"));
            if (!result.IsSuccess) content.ErrorText = result.Error.Message;
        });
        dialog.Controls.Add(new Panel
        {
            Dock = Edges.Fill,
            Padding = new(12),
            Controls = [heading, Bar(topics, close, online), content]
        });
        await dialog.ShowDialogAsync(this);
    }

    // Keep command examples verbatim, including any Markdown punctuation inside a code block.
    private static string ReadingText(string markdown)
    {
        var body = new System.Text.StringBuilder();
        bool code = false;
        foreach (var line in markdown.Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal)) { code = !code; continue; }
            if (line == "# SoloDB Browser") continue;
            body.AppendLine(code ? line : line.TrimStart('#', ' ').Replace("**", "", StringComparison.Ordinal)
                .Replace("`", "", StringComparison.Ordinal));
        }
        return body.ToString().Trim();
    }
}
