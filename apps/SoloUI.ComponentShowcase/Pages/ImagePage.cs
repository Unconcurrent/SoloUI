using SoloUI.Controls;
using SoloUI.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;
using Image = SoloUI.Controls.Image;

namespace SoloUI.ComponentShowcase.Pages;

internal static class ImagePage
{
    internal static Control Create() => new ArtworkPage();

    private sealed class ArtworkPage : StackPanel
    {
        private readonly Bitmap _artwork = CreateArtwork();

        internal ArtworkPage()
        {
            Padding = new(16);
            Spacing = 12;
            CrossAlignment = Alignment.Start;
            Image image = new() { Source = _artwork, Size = new(260, 180) };
            Label description = new() { Text = "Fit centres the whole picture. Unfilled space shows the background beneath the image." };
            Button sizing = new() { Text = "Sizing: Fit" };
            sizing.Click += (_, _) =>
            {
                image.Sizing = (ImageSizing)(((int)image.Sizing + 1) % 4);
                sizing.Text = "Sizing: " + image.Sizing;
                description.Text = image.Sizing switch
                {
                    ImageSizing.Fill => "Fill covers the box and crops the excess.",
                    ImageSizing.Stretch => "Stretch fills both axes independently.",
                    ImageSizing.Original => "Original draws one logical unit per source pixel at the start edge.",
                    _ => "Fit centres the whole picture.",
                };
                return default;
            };
            Button disabled = new() { Text = "Enable / disable image" };
            disabled.Click += (_, _) => { image.Enabled = !image.Enabled; return default; };
            Controls.Add(new Label { Text = "Image: sizing and disabled colour mixing" });
            Controls.Add(image);
            Controls.Add(sizing);
            Controls.Add(disabled);
            Controls.Add(description);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _artwork.Dispose(); }
            base.Dispose(disposing);
        }
    }

    private static Bitmap CreateArtwork()
    {
        byte[] pixels = new byte[96 * 48 * 4];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 96; x++)
            {
                int at = ((y * 96) + x) * 4;
                pixels[at] = (byte)(x * 255 / 95);
                pixels[at + 1] = (byte)(y * 255 / 47);
                pixels[at + 2] = (byte)(((x / 12) + (y / 12)) % 2 == 0 ? 220 : 60);
                pixels[at + 3] = 255;
            }
        }
        return new(96, 48, pixels);
    }
}
