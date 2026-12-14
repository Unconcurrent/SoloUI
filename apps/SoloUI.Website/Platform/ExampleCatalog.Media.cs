using System.Runtime.InteropServices.JavaScript;
using SoloUI.Controls;
using SoloUI.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Window Media(int width)
    {
        var status = new Label { Text = "Choose an image action" };
        var search = new TextBox { Placeholder = "Find a bundled icon", Visible = false };
        var find = new Button { Text = "Find", Icon = Lucide.Get("search"), Style = ButtonStyle.Secondary };
        var open = new Button { Text = "Open image", Icon = Lucide.Get("image"), Style = ButtonStyle.Secondary };
        var import = new Button { Text = "Import file", Icon = Lucide.Get("file-up"), Style = ButtonStyle.Secondary };
        var window = Stack(width, 148, Row(find, open, import), search, status);
        find.Click += (_, _) => { search.Visible = !search.Visible; if (search.Visible) { search.Focus(); } return default; };
        search.TextChanged += (_, _) =>
        {
            int matches = Lucide.Names.Count(name => name.Contains(search.Text, StringComparison.OrdinalIgnoreCase));
            status.Text = $"{matches} matching icons";
            return default;
        };
        open.Click += async (_, _) =>
        {
            byte[] pixels = new byte[96 * 48 * 4];
            for (int y = 0; y < 48; y++)
            {
                for (int x = 0; x < 96; x++)
                {
                    int at = (y * 96 + x) * 4;
                    pixels[at] = (byte)(80 + y * 3);
                    pixels[at + 1] = (byte)(80 + x);
                    pixels[at + 2] = (byte)(160 - y);
                    pixels[at + 3] = 255;
                }
            }
            using var image = new Bitmap(96, 48, pixels);
            await PreviewImage(window, image);
            status.Text = "Image preview closed";
        };
        import.Click += async (_, _) =>
        {
            string encoded = await ChooseImage();
            if (encoded.Length == 0) { status.Text = "No image selected"; return; }
            var decoded = Bitmap.Decode(Convert.FromBase64String(encoded));
            if (!decoded.IsSuccess) { status.Text = decoded.Error.Message; return; }
            using var image = decoded.Value;
            status.Text = $"Imported {image.Width} by {image.Height} image";
            await PreviewImage(window, image);
        };
        return window;
    }

    private static async ValueTask PreviewImage(Window owner, Bitmap image)
    {
        var close = new Button { Text = "Close", Dock = Edges.Bottom };
        using var dialog = new Dialog
        {
            Title = "Image preview",
            Size = new(250, 145),
            Theme = Theme.White,
            CancelButton = close,
            Controls = [close, new Image { Source = image, Dock = Edges.Fill, Sizing = ImageSizing.Fit }],
        };
        close.Click += (_, _) => { dialog.DialogResult = DialogResult.OK; return default; };
        _ = await dialog.ShowDialogAsync(owner);
    }

    [JSImport("chooseImage", "soloui-website")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    private static partial Task<string> ChooseImage();
}
