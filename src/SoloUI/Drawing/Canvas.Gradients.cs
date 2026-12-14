using System.Drawing;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    /// <summary>Fills a snapped rectangle with the supplied local linear gradient.</summary>
    public void FillRectangle(in RectangleF bounds, in LinearGradient gradient)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        FillPhysicalGradient(PixelGeometry.RoundBounds(bounds, _origin, _scale), gradient, _origin);
    }

    internal void FillPhysicalRectangle(Rectangle bounds, in LinearGradient gradient, PhysicalPoint origin)
    {
        EnsurePainting();
        FillPhysicalGradient(new(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom), gradient, origin);
    }

    private void FillPhysicalGradient(PixelEdges edges, in LinearGradient gradient, PhysicalPoint origin)
    {
        GradientSampler brush = new(gradient, origin, _scale);
        if (!brush.IsTransparent && edges.Right > edges.Left && edges.Bottom > edges.Top)
        {
            _paths.FillRounded(this, new(edges.Left, edges.Top, edges.Right, edges.Bottom, 0, 0), 0, brush);
        }
    }

    /// <summary>Fills a rounded rectangle with the supplied local linear gradient.</summary>
    public void FillRoundedRectangle(RectangleF bounds, float radius, LinearGradient gradient)
    {
        EnsurePainting();
        ValidateRounded(bounds, radius);
        GradientSampler brush = new(gradient, _origin, _scale);
        if (!brush.IsTransparent && RoundedGeometry(bounds, radius, 0) is { } shape)
        {
            _paths.FillRounded(this, shape, 0, brush);
        }
    }

    internal void DrawRoundedRectangle(RectangleF bounds, float radius, LinearGradient gradient, float width)
    {
        EnsurePainting();
        ValidateRounded(bounds, radius);
        ValidateStrokeWidth(width);
        if (width == 0) { return; }
        GradientSampler brush = new(gradient, _origin, _scale);
        if (!brush.IsTransparent && RoundedGeometry(bounds, radius, (double)width * _scale) is { } shape)
        {
            _paths.FillRounded(this, shape, 0, brush);
        }
    }

    /// <summary>Fills an antialiased ellipse with the supplied local linear gradient.</summary>
    public void FillEllipse(RectangleF bounds, LinearGradient gradient)
    {
        EnsurePainting();
        PixelGeometry.Validate(bounds);
        GradientSampler brush = new(gradient, _origin, _scale);
        if (!brush.IsTransparent) { _paths.FillEllipse(this, bounds, 0, gradient: brush); }
    }

    /// <summary>Fills a path with the supplied local linear gradient and grayscale antialiasing.</summary>
    public void FillPath(DrawingPath path, LinearGradient gradient) => FillPath(path, gradient, FillRule.NonZero);

    /// <summary>Fills a path with the supplied gradient, antialiasing and winding rule.</summary>
    public void FillPath(DrawingPath path, LinearGradient gradient, FillRule fillRule)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(path);
        if (fillRule is not (FillRule.NonZero or FillRule.EvenOdd))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule));
        }

        GradientSampler brush = new(gradient, _origin, _scale);
        if (!brush.IsTransparent) { _paths.Fill(this, path, 0, fillRule, gradient: brush); }
    }
}
