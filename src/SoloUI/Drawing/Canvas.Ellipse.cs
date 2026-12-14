using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    /// <summary>Fills the ellipse inscribed in the logical rectangle with grayscale antialiasing.</summary>
    /// <param name="bounds">Finite nonnegative extents; an empty extent draws nothing.</param>
    /// <param name="color">The straight-alpha encoded-sRGB colour; Empty is invalid.</param>
    public void FillEllipse(RectangleF bounds, Color color)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        uint pixel = PixelOperations.Premultiply(color);
        if (pixel >> 24 != 0) { _paths.FillEllipse(this, bounds, pixel); }
    }

    /// <summary>Draws a centered antialiased stroke along the ellipse inscribed in the logical rectangle.</summary>
    /// <param name="bounds">Finite nonnegative extents; an empty extent draws nothing.</param>
    /// <param name="color">The straight-alpha encoded-sRGB colour; Empty is invalid.</param>
    /// <param name="width">Nonnegative finite logical thickness; zero draws nothing.</param>
    public void DrawEllipse(RectangleF bounds, Color color, float width = 1)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        ValidateStrokeWidth(width);
        uint pixel = PixelOperations.Premultiply(color);
        if (width != 0 && pixel >> 24 != 0) { _paths.FillEllipse(this, bounds, pixel, (double)width * _scale); }
    }
}
