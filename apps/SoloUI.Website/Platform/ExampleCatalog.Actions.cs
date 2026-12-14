using SoloUI.Audio;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Controls.Terminal;
using SoloUI.Input;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Window Buttons(int width)
    {
        var state = new Label { Text = "Ready" };
        var save = new Button { Text = "Save" };
        var preview = new Button { Text = "Preview", Style = ButtonStyle.Secondary };
        var delete = new Button { Text = "Delete", Style = ButtonStyle.Destructive };
        save.Click += (_, _) => { state.Text = "Saved"; return default; };
        preview.Click += (_, _) => { state.Text = "Preview ready"; return default; };
        delete.Click += (_, _) => { state.Text = "Deleted. Save creates another draft."; return default; };
        return Stack(width, 120, Row(save, preview, delete), state);
    }

    private static Window Menus(int width)
    {
        var state = new Label { Text = "Document ready", Dock = Edges.Fill, Padding = new(18) };
        var fresh = new MenuItem("&New");
        var save = new MenuItem("&Save") { Shortcut = new Shortcut(Key.S, KeyModifiers.Primary) };
        var quit = new MenuItem("&Quit");
        fresh.Click += (_, _) => { state.Text = "New document"; return default; };
        save.Click += (_, _) => { state.Text = "Document saved"; return default; };
        quit.Click += (_, _) => { state.Text = "Document closed. Choose New to start again."; return default; };
        return new Window
        {
            Size = new(width, 188),
            Theme = Theme.White,
            Controls =
            [new MenuBar { Dock = Edges.Top, Controls = [new MenuItem("&File")
                { Submenu = new Menu { Controls = [fresh, save, new Separator(), quit] } }] }, state]
        };
    }

    private static Window Dialogs(int width)
    {
        var state = new Label { Text = "A draft has unsaved changes." };
        var open = new Button { Text = "Review changes" };
        var window = Stack(width, 200, state, open);
        open.Click += async (_, _) =>
        {
            var answer = await MessageDialog.ShowAsync(window, "Save the changes before closing?", new MessageDialogOptions
            {
                Title = "Unsaved changes",
                Buttons = MessageDialogButtons.YesNoCancel,
                Icon = MessageDialogIcon.Warning,
            });
            state.Text = answer.IsSuccess ? "Response: " + answer.Value : answer.Error.Message;
        };
        return window;
    }

    private static Window Audio(int width)
    {
        var samples = new float[48_000];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = .1f * MathF.Sin(2 * MathF.PI * 440 * i / samples.Length) * (1 - (float)i / samples.Length);
        }
        var clip = SoundClip.FromPcm(new PcmFormat(48_000, 1), samples);
        var status = new Label { Text = "One-second PCM clip / 48 kHz mono" };
        var play = new Button { Text = "Play short sound", Icon = Lucide.Get("play") };
        play.Click += async (_, _) =>
        {
            if (Application.Current is not { } app) { return; }
            var result = await app.Audio.PlayAsync(clip, gain: .3f);
            if (!result.IsSuccess) { status.Text = result.Error.Message; return; }
            status.Text = "Playing one-second PCM clip";
            var completion = await result.Value.Completion;
            status.Text = completion.IsSuccess
                ? completion.Value ? "Played one-second PCM clip" : "Playback stopped"
                : completion.Error.Message;
        };
        return Stack(width, 108, status, play);
    }

    private static Window Terminal(int width) => new()
    {
        Title = "TerminalControl",
        Size = new(width, 140),
        Theme = Theme.White,
        Controls = [TerminalPane()],
    };

    private static TerminalControl TerminalPane()
    {
        var pane = new TerminalControl { Dock = Edges.Fill };
        pane.Transport = new EchoTransport(pane);
        pane.AppendOutput("PS> dotnet --version\r\n10.0.401\r\n\r\nPS> \u001b[36mBuild ready\u001b[0m\r\n"u8);
        return pane;
    }

    private sealed class EchoTransport(TerminalControl pane) : ITerminalTransport
    {
        public ValueTask SendAsync(ReadOnlyMemory<byte> bytes)
        {
            Span<byte> single = stackalloc byte[1];
            foreach (byte value in bytes.Span)
            {
                if (value == 13) { pane.AppendOutput("\r\n"u8); }
                else if (value == 127) { pane.AppendOutput("\b \b"u8); }
                else { single[0] = value; pane.AppendOutput(single); }
            }
            return default;
        }
        public ValueTask ResizeAsync(int columns, int rows) => default;
    }

    private static Window Web(int width) => new()
    {
        Title = "WebView",
        Size = new(width, 184),
        Theme = Theme.White,
        Controls = [WebDocument()],
    };

    private static WebView WebDocument()
    {
        var page = new WebView { Dock = Edges.Fill, DataMode = WebViewDataMode.Persistent, AllowPageDrops = false };
        page.StatusChanged += async (_, state) =>
        {
            if (state == WebViewStatus.Ready) { _ = await page.LoadHtmlAsync(_webDocument); }
        };
        return page;
    }

    private const string _webDocument = """
        <!doctype html><html lang="en"><meta charset="utf-8"><style>
        body { margin:0; background:#e4edf9; color:#17243a; font:16px system-ui,sans-serif }
        main { margin:20px; padding:18px 21px; border:1px solid #b7cbe7; border-radius:7px; background:#fff }
        p { margin:0 0 5px } small { color:#35518b; letter-spacing:.09em; font-weight:600 }
        h1 { margin:3px 0 7px; font:700 24px system-ui,sans-serif }
        </style><main><small>LOCAL DOCUMENT</small><h1 contenteditable="true" spellcheck="false">Release notes</h1>
        <p>This page is running inside an embedded WebView.</p></main></html>
        """;
}
