using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

internal readonly record struct OutlineStroke(RectangleF Bounds, Color Ink, float Width)
{
    internal void Paint(Canvas canvas) => canvas.DrawRectangle(Bounds, Ink, Width);
}

internal sealed class PreparedOutline(PreparedOutline.ResolveStroke resolve) : VisualPart
{
    internal delegate OutlineStroke? ResolveStroke(in PaintContext context);

    public override SizeF Measure(SizeF available) => SizeF.Empty;

    public override void Arrange(RectangleF bounds) { }

    public override void Paint(in PaintContext context)
    {
        if (resolve(context) is { } stroke) { stroke.Paint(context.Canvas); }
    }
}
