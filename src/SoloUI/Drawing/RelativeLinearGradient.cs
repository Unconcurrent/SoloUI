using System.Drawing;

namespace SoloUI.Drawing;

/// <summary>A linear gradient whose endpoints are expressed as fractions of its painting bounds.</summary>
public sealed class RelativeLinearGradient
{
    private readonly LinearGradient _relative;

    /// <summary>Creates a gradient. Fractional coordinates outside the bounds are allowed.</summary>
    public RelativeLinearGradient(PointF start, PointF end, Color startColor, Color endColor) =>
        _relative = new(start, end, startColor, endColor);

    /// <summary>Resolves the endpoints against the complete logical bounds of the surface.</summary>
    public LinearGradient Resolve(RectangleF bounds) =>
        new(ResolvePoint(bounds, _relative.Start), ResolvePoint(bounds, _relative.End),
            _relative.StartColor, _relative.EndColor);

    private static PointF ResolvePoint(RectangleF bounds, PointF point) =>
        new(bounds.X + point.X * bounds.Width, bounds.Y + point.Y * bounds.Height);
}
