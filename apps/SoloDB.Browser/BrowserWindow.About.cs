using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private bool _aboutOpen;
    internal static string ReleaseVersion => typeof(Program).Assembly.GetName().Version!.ToString(3);

    internal async Task ShowAbout()
    {
        if (_aboutOpen || !IsActive) return;
        _aboutOpen = true;
        try
        {
            using var dialog = new Dialog
            {
                Title = "About SoloDB Browser",
                Size = new(750, 546),
                MinimumSize = new(660, 422)
            };
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("solodb-browser.png")!;
            using var logo = Bitmap.Load(stream).Value;
            var owl = new Image { Dock = Edges.Left, Size = new(72, 72), Sizing = ImageSizing.Fit, Source = logo };
            var title = Heading("SoloDB Browser   " + ReleaseVersion);
            title.Font = new("JetBrains Mono", 20, 600);
            title.Size = new(0, 40);
            var header = new Panel
            {
                Dock = Edges.Top,
                Size = new(0, 80),
                Controls =
                [
                    owl,
                    new Panel
                    {
                        Dock = Edges.Fill,
                        Padding = new(16, 0),
                        Controls = [title, Caption("SoloDB Browser — MIT.")]
                    }
                ]
            };
            const string library = "https://github.com/Unconcurrent/SoloDB/";
            var notice = Line(Link("SoloDB", "https://solodb.org/", 48), Phrase(" —", 24),
                Link("LGPLv3", library + "blob/master/LICENSE.txt", 55),
                Phrase("with the", 71), Link("SoloDB Distribution Exception, version 1.0",
                    library + "blob/master/LICENSE.SPECIAL.txt", 330), Phrase(".", 12));
            var source = Line(Phrase("SoloDB 1.4.3   © Radu Sologub", 246),
                Link("SoloDB source", library + "tree/89500b3bf8b3dd3399f23c5ce89c6317a2b0a178", 124));
            var credit = new Panel
            {
                Dock = Edges.Top,
                Size = new(0, 56),
                Controls =
                [
                    Line(Phrase("Special thanks to", 143), Link("余超 (fxyc87)", "https://github.com/fxyc87", 106),
                        Phrase("for pioneering desktop browsing", 260)),
                    Line(Phrase("for SoloDB with", 127), Link("SoloDbManager", "https://github.com/fxyc87/SoloDbManager", 102),
                        Phrase(".", 16))
                ]
            };
            using var license = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Browser.License")!);
            var terms = Area(true);
            terms.Name = "SoloDB Browser MIT License";
            terms.Font = new("JetBrains Mono", 13);
            terms.WordWrap = true;
            terms.Text = await license.ReadToEndAsync();
            var close = new Button { Dock = Edges.Right, Size = new(92, 30), Text = "Close" };
            close.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
            dialog.CancelButton = close;
            var footer = Bar(close, Link("Browser source", "https://github.com/Unconcurrent/SoloUI/tree/master/apps/SoloDB.Browser", 134),
                Link("SoloUI", "https://soloui.seriousbit.com/", 76));
            footer.Dock = Edges.Bottom;
            dialog.Controls.Add(new Panel
            {
                Dock = Edges.Fill,
                Padding = new(18),
                Controls = [header, notice, source, Heading("Acknowledgments"), credit, Heading("SoloDB Browser license"), footer, terms]
            });
            await dialog.ShowDialogAsync(this);
        }
        finally { _aboutOpen = false; }

        static Panel Line(params Control[] parts) => new() { Dock = Edges.Top, Size = new(0, 26), Controls = [.. parts] };
        static Label Phrase(string text, int width) => new()
        {
            Text = text,
            Font = new("JetBrains Mono", 13),
            VerticalTextAlignment = Alignment.Center,
            Dock = Edges.Left,
            Size = new(width, 26)
        };
        static LinkLabel Link(string text, string url, int width)
        {
            var link = new LinkLabel
            {
                Text = text,
                Font = new("JetBrains Mono", 13),
                LinkUri = new Uri(url),
                ToolTipText = url,
                ShowNewWindowIndicator = false,
                Dock = Edges.Left,
                Size = new(width, 26)
            };
            link.Click += async (_, _) =>
            {
                var result = await Application.Current!.OpenUrlAsync(link.LinkUri);
                if (!result.IsSuccess) link.ToolTipText = result.Error.Message;
            };
            return link;
        }
    }
}
