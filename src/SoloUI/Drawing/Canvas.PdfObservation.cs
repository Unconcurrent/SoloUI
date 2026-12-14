using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    internal void RefuseUnrecordedPdfPaint(string description)
    {
        if (PdfObservation is { ObservationFailure: null } observer && ExportBounds is { Width: > 0, Height: > 0 })
        {
            observer.CannotRecord(description);
        }
    }

    internal void ReadObservationPixels(Rectangle bounds, Span<byte> destination)
    {
        int bytes = bounds.Width * 4;
        int source = bounds.Y * TargetStride + bounds.X * 4;
        Span<byte> pixels = TargetPixels;
        for (int y = 0; y < bounds.Height; y++)
        {
            pixels.Slice(source, bytes).CopyTo(destination.Slice(y * bytes, bytes));
            if (StraightRgba) { PixelOperations.ToBitmapPixels(destination.Slice(y * bytes, bytes)); }
            source += TargetStride;
        }
    }
}
