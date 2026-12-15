namespace PackageConsumer;

internal static class Program
{
    private const string _png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aXxkAAAAASUVORK5CYII=";

    // A gray 9 x 7 image, also used by the decoder conformance tests.
    private const string _jpeg = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAIBAQEBAQIBAQECAgICAgQDAgICAgUEBAMEBgUGBgYFBgYGBwkIBgcJBwYGCAsICQoK"
        + "CgoKBggLDAsKDAkKCgr/wAALCAAHAAkBAREA/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUF"
        + "BAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVW"
        + "V1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi"
        + "4+Tl5ufo6erx8vP09fb3+Pn6/9oACAEBAAA/APFP2V/+CU2iYtv9Ate38S19S/8ADqbRP+fC0/76Wv/Z";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--records"]) { return RecordsDemo.Run(); }
        if (args is ["--edit"]) { return RunOrderEditor(); }
        using var app = new Application { Backend = DesktopBackend.Auto };
        using Bitmap png = Decode(_png, 1, 1);
        using Bitmap jpeg = Decode(_jpeg, 9, 7);
        Icon icon = Lucide.Get("package-check");
        var document = new TextDocument("External NuGet consumer");
        var editor = new TextArea(document) { Dock = Edges.Top, VisibleLines = 2 };
        var mirror = new Label(document) { Dock = Edges.Top };
        var assets = new Artwork { Dock = Edges.Fill };
        var painted = false;
        assets.Paint += (object _, in PaintContext paint) =>
        {
            paint.Canvas.DrawIcon(icon, new(8, 8, 24, 24), paint.Theme.Foreground);
            DrawSample(paint, "Inter", "Packaged text", 8);
            DrawSample(paint, "JetBrains Mono", "Mono 123", 32);
            DrawSample(paint, "Noto Emoji", "🙂", 56);
            painted = true;
            return default;
        };

        using var window = new Window
        {
            Title = "SoloUI package consumer",
            Icon = OrderEditor.Mark,
            Size = new(420, 240),
            Controls = [editor, mirror, new Image { Dock = Edges.Left, Size = new(32, 32), Source = png },
                new Image { Dock = Edges.Left, Size = new(32, 32), Source = jpeg }, assets],
        };
        editor.KeyDown += (_, input) =>
        {
            if (input.Key == Key.F12) mirror.Text = "F12 reached the package consumer";
            return default;
        };
        var settled = false;
        var timer = new UITimer(window) { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += async (_, _) =>
        {
            if (!app.Fonts.ContainsFamily("Inter") || !app.Fonts.ContainsFamily("JetBrains Mono") ||
                !app.Fonts.ContainsFamily("Noto Emoji"))
                throw new InvalidOperationException("The bundled font catalogue is incomplete.");
            if (!painted) throw new InvalidOperationException("The native window did not paint its content.");
            document.Replace(0, document.Length, "Packaged editor update");
            if (mirror.Text != "Packaged editor update") throw new InvalidOperationException("The shared editor did not update.");
            settled = await window.CloseAsync();
        };
        app.Dispatcher.Post(timer.Start);
        var result = app.Run(window);
        if (!result.IsSuccess || !settled || !painted) throw new InvalidOperationException("The package consumer failed.", result.Error);
        Console.WriteLine($"PASS package assets, paint, shared editor and close on {Environment.OSVersion}; " +
            $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}; " +
            $"dynamic code={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");
        return 0;
    }

    private static int RunOrderEditor()
    {
        using var app = new Application();
        using var window = OrderEditor.Create(app);
        var result = app.Run(window);
        if (!result.IsSuccess) { Console.Error.WriteLine(result.Error.Message); }
        return result.IsSuccess ? 0 : 1;
    }

    private static Bitmap Decode(string data, int width, int height)
    {
        var decoded = Bitmap.Decode(Convert.FromBase64String(data));
        if (!decoded.IsSuccess) throw new InvalidOperationException("A packaged decoder failed.", decoded.Error);
        Bitmap image = decoded.Value;
        if (image.Width == width && image.Height == height) return image;
        image.Dispose();
        throw new InvalidOperationException("The decoded image dimensions are incorrect.");
    }

    private static void DrawSample(in PaintContext paint, string family, string text, float y)
    {
        Font font = new(family, 16);
        if (paint.Canvas.MeasureString(text, font, new(240, 24)).Width <= 0)
            throw new InvalidOperationException("The bundled text renderer did not measure its sample.");
        paint.Canvas.DrawString(text, font, new(44, y, 240, 24), paint.Theme.Foreground);
    }

    private sealed class Artwork : PaintBox
    {
        internal Artwork()
        {
            Composition.Add(new Box { Border = true }, CompositionLayer.Background);
        }
    }
}
