using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Export;

internal sealed partial class PdfPageCapture
{
    internal void ObserveRaster(Control control, in PaintContext context, VisualPart? part = null)
    {
        var canvas = context.Canvas;
        Rectangle bounds = ObservationFailure is null ? canvas.ExportBounds : Rectangle.Empty;
        if (part?.PaintBounds is { } declared) { bounds = Rectangle.Intersect(bounds, canvas.Snap(declared)); }
        canvas.PdfObservation = null;
        try
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                PaintOriginal(control, context, part);
                return;
            }
            using var image = new Bitmap(bounds.Width, bounds.Height);
            var before = new byte[bounds.Width * bounds.Height * 4];
            canvas.ReadObservationPixels(bounds, before);
            PaintOriginal(control, context, part);
            var after = image.WritablePixels;
            canvas.ReadObservationPixels(bounds, after);
            if (KeepOpaqueChanges(before, after)) { Image(image, bounds, bounds); }
        }
        finally { canvas.PdfObservation = this; }
    }

    private bool KeepOpaqueChanges(ReadOnlySpan<byte> before, Span<byte> after)
    {
        bool changed = false;
        for (int i = 0; i < after.Length; i += 4)
        {
            Span<byte> pixel = after.Slice(i, 4);
            if (pixel.SequenceEqual(before.Slice(i, 4))) { pixel.Clear(); }
            else if (pixel[3] != 255)
            {
                CannotRecord("A custom painter changed a transparent screen pixel.");
                return false;
            }
            else { changed = true; }
        }
        return changed;
    }
}
