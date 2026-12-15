using SoloUI.Audio;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Panel[] MediaTiles() =>
    [
        Tile("PaintBox · layered ink", Frame(CanvasExample.CreateControls())),
        Tile("Image · selectable sizing", ImageSpecimen()),
        Tile("PlaybackBar · audio stream", new CatalogPlayback()),
        Tile("TerminalControl · local echo", TerminalPane()),
        Tile("WebView · image and video streams", WebDocument()),
    ];

    private static readonly Lazy<Bitmap> _catalogPrint = new(MakePrint);

    private static Panel ImageSpecimen()
    {
        var image = new Image
        {
            Name = "CatalogImage",
            Source = _catalogPrint.Value,
            Sizing = ImageSizing.Fit,
            BackColor = System.Drawing.Color.FromArgb(231, 238, 228),
            Dock = Edges.Fill,
        };
        var sizes = Enum.GetValues<ImageSizing>();
        var sizing = new ComboBox
        {
            Name = "CatalogImageSizing",
            Items = sizes.Select(x => x.ToString()).ToArray(),
            SelectedIndex = Array.IndexOf(sizes, image.Sizing),
            Dock = Edges.Top,
            Margin = new(0, 0, 0, 6),
        };
        sizing.SelectionChanged += (_, _) =>
        {
            if (sizing.SelectedIndex >= 0) image.Sizing = sizes[sizing.SelectedIndex];
            return default;
        };
        return Frame(sizing, image);
    }

    private static Bitmap MakePrint()
    {
        const int width = 160, height = 100;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var floor = 66 + 9 * Math.Sin(x / 19d) + 4 * Math.Sin(x / 9d);
                var peak = 53 - 32 * Math.Max(0, 1 - Math.Abs(x - 101) / 46d);
                var sun = (x - 47) * (x - 47) + (y - 34) * (y - 34) < 126;
                (byte red, byte green, byte blue) = y > floor ? ((byte)32, (byte)70, (byte)58) :
                    y > peak ? ((byte)65, (byte)115, (byte)101) :
                    sun ? ((byte)211, (byte)127, (byte)86) : ((byte)236, (byte)216, (byte)183);
                int offset = (y * width + x) * 4;
                pixels[offset] = blue;
                pixels[offset + 1] = green;
                pixels[offset + 2] = red;
                pixels[offset + 3] = 255;
            }
        }
        return new Bitmap(width, height, pixels);
    }

    private sealed class CatalogPlayback : StackPanel
    {
        private readonly PlaybackBar _playback = new() { Name = "CatalogPlayback" };
        private readonly Label _status = new() { Name = "CatalogPlaybackStatus", Text = "Stream a stereo AAC recording." };

        internal CatalogPlayback()
        {
            Spacing = 5;
            var load = new Button { Name = "LoadCatalogTrack", Text = "Load sample track", Style = ButtonStyle.Secondary };
            load.Click += async (_, _) =>
            {
                if (_playback.Player is not null) return;
                if (Application.Current is not { } app) return;
                var created = app.Audio.CreatePlayer();
                if (!created.IsSuccess) { _status.Text = created.Error.Message; return; }
                var player = created.Value;
                _playback.Player = player;
                _status.Text = "Loading track…";
                var address = new Uri(AudioAddress());
                var metadata = IsExample(address) ? new AudioMetadata { Title = "El Magicia", Artist = "Kevin MacLeod" } : null;
                var loaded = await player.LoadStreamingAsync(address, metadata);
                if (_playback.Player != player) return;
                _status.Text = loaded.IsSuccess ? "Play, pause or seek." : loaded.Error.Message;
                if (!loaded.IsSuccess)
                {
                    _playback.Player = null;
                    await player.DisposeAsync();
                }
            };
            Controls = [load, _playback, _status];
            if (IsExample(new Uri(AudioAddress())))
            {
                AddCredit("El Magicia · Kevin MacLeod",
                    "https://incompetech.com/music/royalty-free/index.html?Search=Search&isrc=USUAN1100242");
                AddCredit("CC BY 4.0 · transcoded to AAC", "https://creativecommons.org/licenses/by/4.0/");
            }
        }

        private static bool IsExample(Uri uri) => uri.AbsolutePath.EndsWith("/el-magicia.m4a", StringComparison.Ordinal);

        private void AddCredit(string text, string url)
        {
            var credit = new LinkLabel { Text = text, LinkUri = new Uri(url) };
            credit.Click += async (_, _) =>
            {
                if (Application.Current is not { } app) return;
                var opened = await app.OpenUrlAsync(credit.LinkUri);
                if (!opened.IsSuccess) _status.Text = opened.Error.Message;
            };
            Controls.Add(credit);
        }

        protected override void OnDetached(Window window)
        {
            if (_playback.Player is { } player)
            {
                _playback.Player = null;
                if (Application.Current is { IsRunning: true } app) app.Dispatcher.Post(player.DisposeAsync);
            }
            base.OnDetached(window);
        }
    }

    [System.Runtime.InteropServices.JavaScript.JSImport("audioAddress", "soloui-website")]
    private static partial string AudioAddress();
}
