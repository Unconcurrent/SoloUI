using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    /// <summary>Fills a rounded rectangle with snapped outer edges and antialiased corners.</summary>
    /// <param name="bounds">The outer rectangle in logical units.</param>
    /// <param name="radius">Nonnegative finite corner radius, clamped to half the smaller physical extent.</param>
    /// <param name="color">The straight-alpha encoded-sRGB fill colour.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside its paint scope.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Bounds or radius is invalid.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    public void FillRoundedRectangle(RectangleF bounds, float radius, Color color)
    {
        EnsurePainting();
        ValidateRounded(bounds, radius);
        if (radius == 0) { FillRectangle(bounds, color); return; }
        uint pixel = PixelOperations.Premultiply(color);
        if (pixel >> 24 != 0 && RoundedGeometry(bounds, radius, 0) is { } shape) { _paths.FillRounded(this, shape, pixel); }
    }

    /// <summary>Draws an antialiased rounded border entirely inside its snapped outer rectangle.</summary>
    /// <param name="bounds">The outer rectangle in logical units.</param>
    /// <param name="radius">Nonnegative finite outer radius, clamped to half the smaller physical extent.</param>
    /// <param name="color">The straight-alpha encoded-sRGB stroke colour.</param>
    /// <param name="width">Nonnegative finite logical stroke thickness; zero draws nothing.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside its paint scope.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Bounds, radius or width is invalid.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    public void DrawRoundedRectangle(RectangleF bounds, float radius, Color color, float width = 1)
    {
        EnsurePainting();
        ValidateRounded(bounds, radius);
        if (radius == 0) { DrawRectangle(bounds, color, width); return; }
        ValidateStrokeWidth(width);
        uint pixel = PixelOperations.Premultiply(color);
        if (width != 0 && pixel >> 24 != 0 && RoundedGeometry(bounds, radius, (double)width * _scale) is { } shape)
        {
            _paths.FillRounded(this, shape, pixel);
        }
    }

    private RoundedRectangleGeometry? RoundedGeometry(RectangleF bounds, float radius, double stroke)
    {
        var edges = PixelGeometry.RoundBounds(bounds, _origin, _scale);
        double width = (double)edges.Right - edges.Left;
        double height = (double)edges.Bottom - edges.Top;
        if (width <= 0 || height <= 0) { return null; }
        double physicalRadius = Math.Min((double)radius * _scale, Math.Min(width, height) / 2);
        return new(edges.Left, edges.Top, edges.Right, edges.Bottom, physicalRadius, stroke);
    }

    internal static void ValidateRounded(RectangleF bounds, float radius)
    {
        PixelGeometry.Validate(bounds);
        if (radius < 0 || !float.IsFinite(radius)) { throw new ArgumentOutOfRangeException(nameof(radius)); }
    }
}
