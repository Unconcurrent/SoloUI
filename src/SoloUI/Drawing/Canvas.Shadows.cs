using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    private readonly RectangleShadowRasterizer _shadows = new();

    /// <summary>Draws a rectangle's analytic Gaussian shadow; the blur radius covers three standard deviations.</summary>
    /// <remarks>The caller declares shadow overflow. This operation uses the current clip and damage without a blur bitmap.</remarks>
    public void DrawRectangleShadow(RectangleF bounds, PointF offset, float blurRadius, Color color)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y)) { throw new ArgumentOutOfRangeException(nameof(offset)); }
        if (blurRadius < 0 || !float.IsFinite(blurRadius)) { throw new ArgumentOutOfRangeException(nameof(blurRadius)); }
        uint pixel = PixelOperations.Premultiply(color);
        if (pixel >> 24 == 0 || bounds.Width == 0 || bounds.Height == 0) { return; }
        double left = LayoutRounding.TranslatedEdge(bounds.X, 0, _scale, _origin.X, offset.X);
        double top = LayoutRounding.TranslatedEdge(bounds.Y, 0, _scale, _origin.Y, offset.Y);
        double right = LayoutRounding.TranslatedEdge(bounds.X, bounds.Width, _scale, _origin.X, offset.X);
        double bottom = LayoutRounding.TranslatedEdge(bounds.Y, bounds.Height, _scale, _origin.Y, offset.Y);
        if (blurRadius == 0)
        {
            FillEdges(LayoutRounding.RoundPhysical(left), LayoutRounding.RoundPhysical(top),
                LayoutRounding.RoundPhysical(right), LayoutRounding.RoundPhysical(bottom), pixel);
        }
        else { _shadows.Draw(this, left, top, right, bottom, (double)blurRadius * _scale, pixel); }
    }

    /// <summary>Draws the supplied immutable shadow metrics behind the given logical rectangle.</summary>
    public void DrawRectangleShadow(RectangleF bounds, RectangleShadow shadow)
        => DrawRectangleShadow(bounds, shadow.Offset, shadow.BlurRadius, shadow.Color);
}
