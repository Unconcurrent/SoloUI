using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

internal readonly record struct RectangleFill(RectangleF Bounds, Color Ink)
{
    internal void Paint(Canvas canvas)
    {
        if (!Ink.IsEmpty) { canvas.FillRectangle(Bounds, Ink); }
    }
}

internal readonly record struct RectangleFills(RectangleFill First, RectangleFill Second = default)
{
    internal void Paint(Canvas canvas)
    {
        First.Paint(canvas);
        Second.Paint(canvas);
    }
}

internal sealed class PreparedFills(PreparedFills.ResolveFills resolve, Func<SizeF>? measure = null, bool translates = false)
    : VisualPart(translates ? typeof(PreparedFills) : typeof(void)), IProjectedLeafVisual
{
    private RectangleF _bounds;

    internal delegate RectangleFills ResolveFills(in RectangleF bounds, in PaintContext context);

    public override SizeF Measure(SizeF available) => measure?.Invoke() ?? SizeF.Empty;

    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    public override void Paint(in PaintContext context) => PaintProjected(in context, in _bounds);

    public void PaintProjected(in PaintContext context, in RectangleF bounds) => resolve(in bounds, in context).Paint(context.Canvas);
}
