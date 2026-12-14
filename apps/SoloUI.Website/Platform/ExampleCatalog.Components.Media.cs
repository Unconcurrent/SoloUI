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
                var loaded = await player.LoadPcmAsync(new CatalogTrack(),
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

    private sealed class CatalogTrack : IPcmSource
    {
        private const int _rate = 48_000;
        private const int _frames = _rate * 16;
        private int _frame;
        public PcmFormat Format => new(_rate, 1);
        public TimeSpan? Duration => TimeSpan.FromSeconds(16);
        public bool CanSeek => true;

        public ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = Math.Min(samples.Length, _frames - _frame);
            for (int i = 0; i < count; i++, _frame++)
            {
                double phase = (double)(_frame % _rate) / _rate;
                double note = 220 * Math.Pow(2, (_frame / _rate % 4 * 3) / 12d);
                samples.Span[i] = (float)(0.05 * Math.Sin(2 * Math.PI * note * phase) * Math.Sin(Math.PI * phase));
            }
            return new(count);
        }

        public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _frame = (int)Math.Clamp(position.TotalSeconds * _rate, 0, _frames);
            return new(TimeSpan.FromSeconds((double)_frame / _rate));
        }

        public ValueTask DisposeAsync() => default;
    }
}
