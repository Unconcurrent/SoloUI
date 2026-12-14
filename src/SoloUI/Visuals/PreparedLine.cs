using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

internal readonly record struct LineStroke(PointF Start, PointF End, Color Color, float Width)
{
    internal void Paint(Canvas canvas) => canvas.DrawLine(Start, End, Color, Width);
}

internal sealed class PreparedLine(PreparedLine.ResolveStroke resolve, Func<SizeF>? measure = null)
    : VisualPart(typeof(PreparedLine)), IProjectedLeafVisual
{
    private RectangleF _bounds;

    internal delegate LineStroke ResolveStroke(in RectangleF bounds, in PaintContext context);

    public override SizeF Measure(SizeF available) => measure?.Invoke() ?? SizeF.Empty;

    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    public override void Paint(in PaintContext context) => PaintProjected(in context, in _bounds);

    public void PaintProjected(in PaintContext context, in RectangleF bounds) => resolve(in bounds, in context).Paint(context.Canvas);
}
