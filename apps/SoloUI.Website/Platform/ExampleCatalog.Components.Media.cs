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
        Tile("PlaybackBar · generated track", new CatalogPlayback()),
        Tile("TerminalControl · local echo", TerminalPane()),
        Tile("WebView · editable local page", WebDocument()),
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
        private readonly Label _status = new() { Name = "CatalogPlaybackStatus", Text = "Load a quiet, locally generated track." };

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
                var loaded = await player.LoadAsync(CreateTrack(),
                    new AudioMetadata { Title = "Four bars", Artist = "SoloUI" }, leaveOpen: false);
                if (_playback.Player != player) return;
                _status.Text = loaded.IsSuccess ? "16 seconds · play, pause or seek." : loaded.Error.Message;
                if (!loaded.IsSuccess)
                {
                    _playback.Player = null;
                    await player.DisposeAsync();
                }
            };
            Controls = [load, _playback, _status];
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

    // Give the audio worker the complete short track. A page-side PCM callback cannot run during synchronous layout.
    private static MemoryStream CreateTrack()
    {
        const int rate = 24_000;
        const int barBytes = rate * 4 * sizeof(short);
        const int dataBytes = barBytes * 4;
        var stream = new MemoryStream(44 + dataBytes);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataBytes);
        for (int step = 0; step < 4; step++)
        {
            double note = 220 * Math.Pow(2, step / 4d);
            for (int frame = 0; frame < rate; frame++)
            {
                double phase = Math.PI * frame / rate;
                writer.Write((short)(0.05 * short.MaxValue * Math.Sin(2 * note * phase) * Math.Sin(phase)));
            }
        }
        for (int bar = 1; bar < 4; bar++) { stream.Write(stream.GetBuffer(), 44, barBytes); }
        stream.Position = 0;
        return stream;
    }
}
