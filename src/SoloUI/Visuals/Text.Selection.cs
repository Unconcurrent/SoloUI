using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Visuals;

public partial class Text
{
    private RectangleF[] _selectionRectangles = [];
    private Rectangle[] _selectedInkClips = [];

    private void PaintRange(in PaintContext context, TextLayoutBuffer layout, RectangleF bounds, DevicePoint origin,
        int start, int length, Color colour, bool underline = false)
    {
        TextGeometry geometry = layout.Geometry;
        int count = geometry.CopySelectionRectangles(start, length, default);
        if (count == 0) { return; }
        if (_selectionRectangles.Length < count)
        {
            int growth = _selectionRectangles.Length <= Array.MaxLength / 2 ? _selectionRectangles.Length * 2 : count;
            _selectionRectangles = new RectangleF[Math.Max(count, Math.Max(4, growth))];
        }
        geometry.CopySelectionRectangles(start, length, _selectionRectangles.AsSpan(0, count));
        using var clip = context.Canvas.Clip(bounds);
        for (int index = 0; index < count; index++)
        {
            RectangleF rectangle = _selectionRectangles[index];
            rectangle.Offset((float)origin.X, (float)origin.Y);
            if (underline)
            {
                float width = Math.Min(rectangle.Height, context.Theme.Metrics.BorderWidth);
                rectangle.Y = rectangle.Bottom - width;
                rectangle.Height = width;
            }
            context.Canvas.FillRectangle(rectangle, colour);
        }
    }

    private static void PaintSelectedLines(in PaintContext context, TextRenderer renderer, TextLayoutBuffer layout,
        RectangleF bounds, DevicePoint origin, int start, int end, (Color Fill, Color Ink) colors)
    {
        if (start >= end) { return; }
        TextGeometry geometry = layout.Geometry;
        var lines = layout.Lines;
        var canvas = context.Canvas;
        using var textClip = canvas.Clip(bounds);
        for (int index = geometry.FirstSelectedLine(start); index < lines.Length && lines[index].Start < end; index++)
        {
            var rectangle = geometry.SelectionRectangle(index, start, end);
            if (rectangle.IsEmpty) { continue; }
            rectangle.Offset((float)origin.X, (float)origin.Y);
            if (rectangle.Top >= bounds.Bottom) { break; }
            if (!rectangle.IntersectsWith(bounds)) { continue; }
            canvas.FillRectangle(rectangle, colors.Fill);
            using var selectionClip = canvas.Clip(rectangle);
            renderer.DrawSelectedLine(canvas, lines[index], layout.Font.Size, origin, colors.Ink);
        }
    }

    private ReadOnlyMemory<Rectangle> PaintAuthoredHighlights(Canvas canvas, TextLayoutBuffer layout, DevicePoint origin,
        RectangleF bounds, int start, int end, Color fill)
    {
        if (start >= end) { return default; }
        TextGeometry geometry = layout.Geometry;
        var lines = layout.Lines;
        var view = canvas.Snap(bounds);
        int count = 0;
        int top = view.Top;
        for (int index = geometry.FirstSelectedLine(start); index < lines.Length && lines[index].Start < end; index++)
        {
            var rectangle = geometry.SelectionRectangle(index, start, end);
            if (rectangle.IsEmpty) { continue; }
            rectangle.Offset((float)origin.X, (float)origin.Y);
            if (rectangle.Top >= bounds.Bottom) { break; }
            var clip = Rectangle.Intersect(view, canvas.Snap(rectangle));
            int firstY = Math.Max(top, clip.Top);
            if (clip.Width <= 0 || firstY >= clip.Bottom) { continue; }
            clip = Rectangle.FromLTRB(clip.Left, firstY, clip.Right, clip.Bottom);
            // Adjacent snapped rows must not blend the highlight or glyph coverage twice.
            if (count == _selectedInkClips.Length) { Array.Resize(ref _selectedInkClips, Math.Max(4, count * 2)); }
            _selectedInkClips[count++] = clip;
            top = clip.Bottom;
            canvas.FillPhysicalRectangle(clip, fill);
        }
        return _selectedInkClips.AsMemory(0, count);
    }
}
