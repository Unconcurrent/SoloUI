using System.Drawing;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Visuals;

// One bounded batch of ordered row fills and artwork, with the focus outline drawn after the text.
internal sealed class PreparedRowMarks
{
    private readonly List<Mark> _marks = [];
    private RectangleF _focusBounds;
    private Color _focusColor;
    private float _focusWidth;

    internal void Add(in RectangleF row, Color fill, Artwork? artwork, Color ink)
    {
        if (!fill.IsEmpty || artwork.HasValue) { _marks.Add(new(row, fill, artwork, ink)); }
    }

    internal void SetFocus(in RectangleF bounds, Color color, float width)
    {
        _focusBounds = bounds;
        _focusColor = color;
        _focusWidth = width;
    }

    internal void PaintContent(in PaintContext context)
    {
        foreach (var mark in _marks)
        {
            if (!mark.Row.IntersectsWith(context.Damage)) { continue; }
            if (!mark.Fill.IsEmpty) { context.Canvas.FillRectangle(mark.Row, mark.Fill); }
            if (mark.Artwork is { } image) { context.Canvas.DrawIcon(image.Icon, image.Bounds, mark.Ink); }
        }
    }

    internal void PaintFocus(in PaintContext context)
    {
        if (!_focusColor.IsEmpty) { context.Canvas.DrawRectangle(_focusBounds, _focusColor, _focusWidth); }
    }

    internal void Clear()
    {
        _marks.Clear();
        _focusColor = Color.Empty;
    }

    internal readonly record struct Artwork(Icon Icon, RectangleF Bounds);

    private readonly record struct Mark(RectangleF Row, Color Fill, Artwork? Artwork, Color Ink);
}
