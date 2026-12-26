using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    private byte[] _imageSnapshot = [];
    private byte[] _imageRow = [];

    /// <summary>Gets the pixel dimensions that DrawImage uses for a logical destination before clipping.</summary>
    /// <remarks>
    /// Generate a bitmap at this size to draw it without resampling. Each edge snaps independently at the current
    /// origin and scale, so moving the same rectangle can change its pixel size. A dimension can round to zero.
    /// </remarks>
    /// <param name="destination">A finite rectangle in local coordinates with nonnegative dimensions.</param>
    /// <returns>The width and height of the snapped destination in pixels.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The rectangle is invalid or exceeds the integer size range.</exception>
    /// <exception cref="InvalidOperationException">The canvas is outside its paint callback.</exception>
    public Size PixelSize(RectangleF destination)
    {
        EnsurePainting();
        PixelGeometry.Validate(destination);
        var (left, top, right, bottom) = PixelGeometry.SnapEdges(destination, _origin, _scale);
        if (right - left > int.MaxValue || bottom - top > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(destination));
        return new Size((int)(right - left), (int)(bottom - top));
    }

    /// <summary>Draws the whole image into a snapped logical rectangle with premultiplied sampling.</summary>
    public void DrawImage(Bitmap image, RectangleF destination) => DrawImage(image, destination, ImageSampling.Default);

    /// <summary>Draws the whole image using the specified premultiplied sampling.</summary>
    public void DrawImage(Bitmap image, RectangleF destination, ImageSampling sampling)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(image);
        DrawImageCore(image, destination, new(0, 0, image.Width, image.Height), sampling);
    }

    /// <summary>Draws a physical-pixel source rectangle into a snapped logical rectangle.</summary>
    public void DrawImage(Bitmap image, RectangleF destination, RectangleF source)
        => DrawImage(image, destination, source, ImageSampling.Default);

    /// <summary>Draws a physical-pixel source rectangle with the specified premultiplied sampling.</summary>
    /// <remarks>Sampling clamps to pixels intersecting the source rectangle. Overlapping self-draws use a reusable snapshot.</remarks>
    public void DrawImage(Bitmap image, RectangleF destination, RectangleF source, ImageSampling sampling)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(image);
        PixelGeometry.Validate(source);
        DrawImageCore(image, destination, new(source.X, source.Y, source.Width, source.Height), sampling);
    }

    private void DrawImageCore(Bitmap image, RectangleF destination, ImageRegion source, ImageSampling sampling)
    {
        _ = image.Pixels;
        PixelGeometry.Validate(destination);
        if (sampling is < ImageSampling.Default or > ImageSampling.Area) { throw new ArgumentOutOfRangeException(nameof(sampling)); }
        if (source.X < 0 || source.Y < 0 || (double)source.X + source.Width > image.Width
            || (double)source.Y + source.Height > image.Height) { throw new ArgumentOutOfRangeException(nameof(source)); }
        if (source.Width == 0 || source.Height == 0 || destination.Width == 0 || destination.Height == 0) { return; }
        Rectangle clip = RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        var (left, top, right, bottom) = PixelGeometry.SnapEdges(destination, _origin, _scale);
        DrawImagePhysical(image, source, left, top, right, bottom, sampling);
    }

    private void DrawImagePhysical(Bitmap image, ImageRegion source, double left, double top, double right, double bottom,
        ImageSampling sampling, Color background = default, float amount = 0, bool recordOnly = false)
    {
        ReadOnlySpan<byte> pixels = image.Pixels;
        Rectangle clip = RasterBounds;
        if (right <= left || bottom <= top) { return; }
        int x0 = (int)Math.Clamp(left, clip.Left, clip.Right);
        int x1 = (int)Math.Clamp(right, clip.Left, clip.Right);
        int y0 = (int)Math.Clamp(top, clip.Top, clip.Bottom);
        int y1 = (int)Math.Clamp(bottom, clip.Top, clip.Bottom);
        if (x1 <= x0 || y1 <= y0) { return; }
        if (ExportTarget is { } capture)
        {
            Rectangle region = Rectangle.Intersect(ExportBounds, Rectangle.FromLTRB(x0, y0, x1, y1));
            RecordImage(capture, image, source, region, left, top, right, bottom, sampling, background, amount);
            if (recordOnly || ExportCapture is not null) { return; }
        }
        if (ReferenceEquals(image, _target))
        {
            if (_imageSnapshot.Length < pixels.Length) { Array.Resize(ref _imageSnapshot, pixels.Length); }
            pixels.CopyTo(_imageSnapshot);
            pixels = _imageSnapshot.AsSpan(0, pixels.Length);
        }

        bool direct = source.X == Math.Floor(source.X) && source.Y == Math.Floor(source.Y)
            && source.Width == right - left && source.Height == bottom - top;
        int bytes = (x1 - x0) * 4;
        if ((!direct || amount != 0) && _imageRow.Length < bytes) { Array.Resize(ref _imageRow, bytes); }
        for (int y = y0; y < y1; y++)
        {
            if (direct)
            {
                int sx = (int)(source.X + (x0 - left));
                int sy = (int)(source.Y + (y - top));
                ReadOnlySpan<byte> original = pixels.Slice(((sy * image.Width) + sx) * 4, bytes);
                if (amount == 0) { BlendPixelsRow(x0, y, original); }
                else
                {
                    original.CopyTo(_imageRow);
                    MixImageRow(_imageRow.AsSpan(0, bytes), background, amount);
                    BlendPixelsRow(x0, y, _imageRow.AsSpan(0, bytes));
                }
            }
            else
            {
                Span<byte> row = _imageRow.AsSpan(0, bytes);
                BitmapResampling.SampleRow(pixels, image.Width, image.Height, source, left, top, right - left,
                    bottom - top, x0, y, row, sampling);
                if (amount != 0) { MixImageRow(row, background, amount); }
                BlendPixelsRow(x0, y, row);
            }
        }
    }

    private void RecordImage(Export.PageCapture capture, Bitmap image, ImageRegion source, Rectangle region,
        double left, double top, double right, double bottom, ImageSampling sampling, Color background, float amount)
    {
        if (region.Width <= 0 || region.Height <= 0) { return; }
        using var visible = new Bitmap(region.Width, region.Height);
        var canvas = new Canvas(visible);
        var local = new Rectangle(0, 0, visible.Width, visible.Height);
        canvas.BeginPaint(Point.Empty, _scale, new[] { local });
        try
        {
            canvas.DrawImagePhysical(image, source, left - region.X, top - region.Y, right - region.X, bottom - region.Y,
                sampling, background, amount);
            canvas.EndPaint();
            capture.Image(visible, region, region);
        }
        finally { canvas.AbortPaint(); }
    }
    private static void MixImageRow(Span<byte> row, Color background, float amount)
    {
        uint mix = (uint)Math.Clamp((int)((amount * 255) + 0.5f), 0, 255);
        for (int i = 0; i < row.Length; i += 4)
        {
            uint alpha = row[i + 3];
            row[i] = (byte)(PixelOperations.Multiply(row[i], 255 - mix)
                + PixelOperations.Multiply(PixelOperations.Multiply(background.B, alpha), mix));
            row[i + 1] = (byte)(PixelOperations.Multiply(row[i + 1], 255 - mix)
                + PixelOperations.Multiply(PixelOperations.Multiply(background.G, alpha), mix));
            row[i + 2] = (byte)(PixelOperations.Multiply(row[i + 2], 255 - mix)
                + PixelOperations.Multiply(PixelOperations.Multiply(background.R, alpha), mix));
        }
    }

}
