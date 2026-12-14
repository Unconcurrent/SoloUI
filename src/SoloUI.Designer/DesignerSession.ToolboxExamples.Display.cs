using System.Drawing;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static Func<Control>? ReadDisplayToolboxTry(DesignTable table)
    {
        if (ReferenceEquals(table, Image.DesignInfo)) { return CreateImageTryExample; }
        return ReferenceEquals(table, PaintBox.DesignInfo) ? CreatePaintTryExample : null;
    }

    private static Image CreateImageExample() => new()
    {
        Name = "PreviewImage",
        Size = new(112, 58),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static StackPanel CreateImageTryExample()
    {
        var image = new PreviewStockImage();
        var sizing = new Button { Text = "Fit / fill", Style = ButtonStyle.Ghost };
        sizing.Click += (_, _) =>
        {
            image.Sizing = image.Sizing == ImageSizing.Fit ? ImageSizing.Fill : ImageSizing.Fit;
            return default;
        };
        return PreviewStack(image, sizing);
    }

    private sealed class PreviewStockImage : Image
    {
        private readonly Drawing.Bitmap _sample;

        internal PreviewStockImage()
        {
            Name = "PreviewImage";
            Size = new(112, 58);
            _sample = new Drawing.Bitmap(24, 12);
            var pixels = _sample.WritablePixels;
            for (int y = 0; y < _sample.Height; y++)
            {
                for (int x = 0; x < _sample.Width; x++)
                {
                    int index = (y * _sample.Width + x) * 4;
                    bool accent = y >= 8 - x / 4;
                    pixels[index] = accent ? (byte)108 : (byte)202;
                    pixels[index + 1] = accent ? (byte)156 : (byte)164;
                    pixels[index + 2] = accent ? (byte)50 : (byte)74;
                    pixels[index + 3] = 255;
                }
            }
            Source = _sample;
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally { if (disposing) { _sample.Dispose(); } }
        }
    }

    private static PaintBox CreatePaintExample() => new()
    {
        Name = "PreviewPaintBox",
        Size = new(120, 40),
        BackColor = _emptyContainerPreviewBackground,
    };

    private static StackPanel CreatePaintTryExample()
    {
        var drawing = new PaintBox { Name = "PreviewPaintBox", Size = new(120, 40) };
        bool alternate = false;
        drawing.Paint += (object _, in PaintContext frame) =>
        {
            frame.Canvas.FillRectangle(new RectangleF(3, 5, 60, 26), alternate ? frame.Theme.Secondary : frame.Theme.Primary);
            frame.Canvas.FillRectangle(new RectangleF(67, 9, 44, 18), frame.Theme.Accent);
            return default;
        };
        var change = new Button { Text = "Change paint", Style = ButtonStyle.Ghost };
        change.Click += (_, _) => { alternate = !alternate; drawing.Invalidate(Affects.Paint); return default; };
        return PreviewStack(drawing, change);
    }
}
