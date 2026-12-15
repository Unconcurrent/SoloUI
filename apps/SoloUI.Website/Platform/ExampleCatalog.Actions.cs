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
        var badge = page.RegisterResource(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            <svg xmlns="http://www.w3.org/2000/svg" width="26" height="20">
              <rect width="26" height="20" rx="5" fill="#2456a3"/><path d="M10 5L19 10L10 15Z" fill="white"/>
            </svg>
            """)), new("image/svg+xml"));
        var clip = page.RegisterResource(() => new ValueTask<Stream>(
            typeof(ExampleCatalog).Assembly.GetManifestResourceStream("Waves.mp4") ?? throw new FileNotFoundException("Waves.mp4")),
            new("video/mp4"));
        page.StatusChanged += async (_, state) =>
        {
            if (state == WebViewStatus.Ready) { _ = await page.LoadHtmlAsync(Document(badge.Url, clip.Url)); }
        };
        return page;
    }

    private static string Document(string badge, string clip) => $$"""
        <!doctype html><html lang="en"><meta charset="utf-8"><style>
        body { margin:0; background:#e4edf9; color:#17243a; font:14px system-ui,sans-serif }
        main { margin:8px; padding:12px; display:flex; align-items:center; gap:16px; border:1px solid #b7cbe7;
               border-radius:7px; background:white }
        section { flex:1 } img { vertical-align:middle } small { color:#35518b; letter-spacing:.07em; font-weight:600 }
        h1 { margin:6px 0; font-size:21px } video { width:54%; max-width:244px; border-radius:5px }
        @media(max-width:420px) { main { gap:8px; padding:8px } small { font-size:10px } h1 { font-size:16px } }
        </style><main><section><img src="{{badge}}" alt=""> <small>STREAMS</small>
        <h1 contenteditable="true" spellcheck="false">Release notes</h1>Play or seek the clip. Edit the title.</section>
        <video controls muted playsinline preload="metadata" src="{{clip}}" aria-label="Wave animation"></video>
        </main></html>
        """;
}
