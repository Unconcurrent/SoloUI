using System.Drawing;

namespace SoloUI.Visuals;

// A bounded set of filled and outlined rectangles in the owner's local coordinates.
internal sealed class PreparedRectangles(PreparedRectangles.CollectMarks collect, int capacity = 0, bool translates = false)
    : VisualPart(translates ? typeof(PreparedRectangles) : typeof(void))
{
    private readonly List<Mark> _marks = new(capacity);
    private RectangleF? _clip;

    internal bool TintFillWithState { get; init; }

    internal delegate void CollectMarks(PreparedRectangles marks, in PreparationContext context);

    public override SizeF Measure(SizeF available) => SizeF.Empty;

    public override void Arrange(RectangleF bounds) { }

    public override void Prepare(PreparationContext context)
    {
        Clear();
        if (context.IsPainting) { collect(this, in context); }
    }

    internal void Clear()
    {
        _marks.Clear();
        _clip = null;
    }

    internal void ClipTo(in RectangleF bounds) => _clip = bounds;

    internal void AddFill(in RectangleF bounds, Color fill) => Add(in bounds, fill, Color.Empty, 0);

    internal void AddOutline(in RectangleF bounds, Color outline, float width) => Add(in bounds, Color.Empty, outline, width);

    internal void Add(in RectangleF bounds, Color fill, Color outline, float width)
    {
        if (!fill.IsEmpty || !outline.IsEmpty) { _marks.Add(new(bounds, fill, outline, width)); }
    }

    public override void Paint(in PaintContext context)
    {
        if (_marks.Count == 0) { return; }
        if (_clip is { } bounds)
        {
            using var clip = context.Canvas.Clip(bounds);
            PaintMarks(context);
        }
        else { PaintMarks(context); }
    }

    private void PaintMarks(in PaintContext context)
    {
        foreach (var mark in _marks)
        {
            if (!mark.Fill.IsEmpty)
            {
                var fill = TintFillWithState ? context.StateColor(mark.Fill) : mark.Fill;
                context.Canvas.FillRectangle(mark.Bounds, fill);
            }
            if (!mark.Outline.IsEmpty) { context.Canvas.DrawRectangle(mark.Bounds, mark.Outline, mark.Width); }
        }
    }

    private readonly record struct Mark(RectangleF Bounds, Color Fill, Color Outline, float Width);
}
