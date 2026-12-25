namespace SoloUI.Drawing;

public sealed partial class Bitmap
{
    /// <summary>Paints a logical canvas into new pixels, using the running application's text and glyph support.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="scale">The pixels per logical unit.</param>
    /// <param name="paint">Draws on the transparent canvas.</param>
    public static Bitmap Paint(int width, int height, float scale, Action<Canvas> paint)
    {
        ArgumentNullException.ThrowIfNull(paint);
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess())
            throw new InvalidOperationException("Paint the bitmap on the UI thread of a running application.");
        var bitmap = new Bitmap(width, height);
        var canvas = new Canvas(bitmap, new Text.TextRenderer(app.TextLayouts, scale, Theme.Black));
        System.Drawing.Rectangle[] damage = [new(0, 0, width, height)];
        canvas.BeginPaint(default, scale, damage);
        try { paint(canvas); }
        catch
        {
            canvas.AbortPaint();
            bitmap.Dispose();
            throw;
        }
        canvas.EndPaint();
        return bitmap;
    }
}
