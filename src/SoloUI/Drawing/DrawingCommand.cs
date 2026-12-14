using System.Drawing;
using Font = SoloUI.Text.Font;

namespace SoloUI.Drawing;

/// <summary>A validated, immutable operation for a drawing sequence.</summary>
public abstract class DrawingCommand
{
    private DrawingCommand() { }

    /// <summary>Creates a solid fill in local coordinates.</summary>
    public static DrawingCommand FillRectangle(RectangleF bounds, Color color)
    {
        ValidateColorBox(bounds, color);
        return new RectangleFill(bounds, color);
    }

    /// <summary>Creates a fitted icon draw with a resolved SVG currentColor.</summary>
    public static DrawingCommand DrawIcon(Icon icon, RectangleF bounds, Color tint)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ValidateColorBox(bounds, tint);
        return new Artwork(icon, bounds, tint);
    }

    /// <summary>Creates a local rounded gradient fill.</summary>
    public static DrawingCommand FillRoundedRectangle(RectangleF bounds, float radius, LinearGradient gradient)
    {
        Canvas.ValidateRounded(bounds, radius);
        _ = PixelOperations.Premultiply(gradient.StartColor);
        _ = PixelOperations.Premultiply(gradient.EndColor);
        return new RoundedFill(bounds, radius, gradient);
    }

    /// <summary>Creates an inside rounded border.</summary>
    public static DrawingCommand DrawRoundedRectangle(RectangleF bounds, float radius, Color color, float width = 1)
    {
        Canvas.ValidateRounded(bounds, radius);
        Canvas.ValidateStrokeWidth(width);
        _ = PixelOperations.Premultiply(color);
        return new RoundedBorder(bounds, radius, color, width);
    }

    /// <summary>Creates an ellipse fill inside the local box.</summary>
    public static DrawingCommand FillEllipse(RectangleF bounds, Color color)
    {
        ValidateColorBox(bounds, color);
        return new EllipseFill(bounds, color);
    }

    /// <summary>Creates a centered ellipse stroke.</summary>
    public static DrawingCommand DrawEllipse(RectangleF bounds, Color color, float width = 1)
    {
        PixelGeometry.Validate(bounds);
        Canvas.ValidateStrokeWidth(width);
        _ = PixelOperations.Premultiply(color);
        return new EllipseStroke(bounds, color, width);
    }

    /// <summary>Captures a copy of the path as it exists when this command is created.</summary>
    public static DrawingCommand DrawPath(DrawingPath path, Color color, float width = 1,
        LineCap cap = LineCap.Butt, LineJoin join = LineJoin.Miter)
    {
        ArgumentNullException.ThrowIfNull(path);
        Canvas.ValidatePathStroke(width, cap, join);
        _ = PixelOperations.Premultiply(color);
        return new PathStroke(path.Snapshot(), color, width, cap, join);
    }

    /// <summary>Creates a centered line using ordinary axis-aligned pixel snapping.</summary>
    public static DrawingCommand DrawLine(PointF start, PointF end, Color color, float width = 1)
    {
        Canvas.ValidateLine(start, end, width);
        _ = PixelOperations.Premultiply(color);
        return new LineStroke(start, end, color, width);
    }

    /// <summary>Creates an analytic shadow behind the local rectangle.</summary>
    public static DrawingCommand DrawRectangleShadow(RectangleF bounds, RectangleShadow shadow)
    {
        ValidateColorBox(bounds, shadow.Color);
        return new Shadow(bounds, shadow);
    }

    /// <summary>Creates a text draw resolved by the destination surface's font context.</summary>
    public static DrawingCommand DrawString(string text, Font font, RectangleF bounds, Color color)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        ValidateColorBox(bounds, color);
        return new Caption(text, font, bounds, color);
    }

    private static void ValidateColorBox(RectangleF bounds, Color color)
    {
        PixelGeometry.Validate(bounds);
        _ = PixelOperations.Premultiply(color);
    }

    internal abstract void Replay(Canvas canvas);

    private sealed class RectangleFill(RectangleF bounds, Color color) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.FillRectangle(bounds, color);
    }

    private sealed class Artwork(Icon icon, RectangleF bounds, Color tint) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawIcon(icon, bounds, tint);
    }

    private sealed class RoundedFill(RectangleF bounds, float radius, LinearGradient gradient) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.FillRoundedRectangle(bounds, radius, gradient);
    }

    private sealed class RoundedBorder(RectangleF bounds, float radius, Color color, float width) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawRoundedRectangle(bounds, radius, color, width);
    }

    private sealed class EllipseFill(RectangleF bounds, Color color) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.FillEllipse(bounds, color);
    }

    private sealed class EllipseStroke(RectangleF bounds, Color color, float width) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawEllipse(bounds, color, width);
    }

    private sealed class PathStroke(DrawingPath snapshot, Color color, float width, LineCap cap, LineJoin join) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawPath(snapshot, color, width, cap, join);
    }

    private sealed class LineStroke(PointF start, PointF end, Color color, float width) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawLine(start, end, color, width);
    }

    private sealed class Shadow(RectangleF bounds, RectangleShadow shadow) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawRectangleShadow(bounds, shadow);
    }

    private sealed class Caption(string text, Font font, RectangleF bounds, Color color) : DrawingCommand
    {
        internal override void Replay(Canvas canvas) => canvas.DrawString(text, font, bounds, color);
    }
}
