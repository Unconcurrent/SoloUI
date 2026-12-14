using System.Drawing;
using System.Text;
using SoloUI.Drawing;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    /// <inheritdoc/>
    protected override void OnPaint(in PaintContext context)
    {
        using var clip = context.Canvas.Clip(GridBounds);
        PaintGrid(context);
        if (!context.Canvas.RasterBounds.IsEmpty) { RememberScrollPaint(context); }
        ObservePaint(context.Canvas);
    }

    private void PaintGrid(in PaintContext context)
    {
        var held = _heldGrid;
        var canvas = context.Canvas;
        var damage = canvas.RasterBounds;
        if (damage.IsEmpty) { return; }
        var strip = ReadPlainStrip(damage);
        var position = held?.Position ?? ReadPosition(CellHeight);
        var rectangles = canvas.PaintDamage;
        if (rectangles.Length == 1)
        {
            PaintGridRows(context, damage, position, held, strip);
        }
        else
        {
            // The damage rectangles are disjoint. Preserve paint order inside each without visiting the gaps.
            foreach (var rectangle in rectangles)
            {
                var region = Rectangle.Intersect(damage, rectangle);
                if (region.Width <= 0 || region.Height <= 0) { continue; }
                using var clip = canvas.ClipPhysical(region);
                PaintGridRows(context, region, position, held, strip);
            }
        }

        var cursor = held is null ? ReadVisibleCaret() : held.Caret;
        if (cursor is { } caret && IsFocused)
        {
            var ink = TerminalCursor;
            canvas.FillRectangle(CursorPaintBounds(caret), ink);
            if (PaintBlockCursor) { PaintCursorGlyph(context, caret, held, ink); }
            if (_composition.Length != 0)
            {
                caret.Width = Math.Max(CellWidth, GridBounds.Width - caret.X);
                canvas.DrawString(_composition, GridFont, caret, TerminalForeground);
            }
        }
    }

    private void PaintGridRows(in PaintContext context, Rectangle damage, ReadingPosition position, HeldGrid? held, ScrollPaint? strip)
    {
        int first = VisibleTimelineStart(position);
        int count = held?.Rows.Length ?? _screen.TimelineLength - first;
        var canvas = context.Canvas;
        long origin = canvas.PhysicalOrigin.Y;
        int firstPixel = LayoutRounding.RoundPhysical(LayoutRounding.SubtractPhysical(damage.Top, origin));
        int lastPixel = LayoutRounding.RoundPhysical(LayoutRounding.SubtractPhysical(damage.Bottom - 1, origin));
        int topRow = Math.Min(RowAtPixel(firstPixel, position.IntoRow), count);
        int bottomRow = Math.Min(RowAtPixel(lastPixel, position.IntoRow) + 1, count);
        if (topRow > 0 && OrdinaryRowReaches(topRow - 1, position.IntoRow, origin, damage.Top)) { topRow--; }
        var columns = PaintColumns(damage, canvas);
        for (int row = topRow; row < bottomRow; row++)
        {
            float top = RowEdge(row, position.IntoRow);
            float bottom = RowEdge(row + 1, position.IntoRow);
            if (held is not null)
            {
                var visible = held.Rows[row];
                PaintRow(visible.Cells, columns, visible.Highlighted && !held.SelectionCleared, top, bottom, context, held.FirstRow + row,
                    marks: visible.FindMarks, flashHeld: ReferenceEquals(_copyFlash?.Held, held) && visible.Highlighted);
            }
            else
            {
                if (first + row < 0) { continue; }
                var visible = _screen.TimelineRow(first + row);
                if (strip is { } target && TryPaintPlainStrip(visible, columns, top, damage, in target, context)) { continue; }
                PaintRow(visible.Cells.AsSpan(0, Math.Min(visible.Cells.Length, _screen.Columns)), columns,
                    IsHighlighted(visible), top, bottom, context, TimelineBase + first + row, rowIndex: first + row,
                    copiedRow: FindCopiedRow(visible, first + row));
            }
        }
    }

    private (int First, int End) PaintColumns(Rectangle damage, Canvas canvas)
    {
        long origin = canvas.PhysicalOrigin.X;
        int limit = _screen.Columns;
        // A two-cell glyph can reach from the preceding column. The fitted right edge is rounded
        // from position plus extent and can cover one pixel beyond the independently snapped grid edge.
        int left = LayoutRounding.RoundPhysical(LayoutRounding.SubtractPhysical((double)damage.Left - 1, origin));
        int right = LayoutRounding.RoundPhysical(LayoutRounding.SubtractPhysical((double)damage.Right - 1, origin));
        return (Math.Max(0, TerminalCellFit.AtPixel(left, CellWidth, canvas.Scale, limit) - 1),
            Math.Min(limit, TerminalCellFit.AtPixel(right, CellWidth, canvas.Scale, limit) + 1));
    }

    private bool OrdinaryRowReaches(int row, float intoRow, long origin, int pixel)
    {
        // A fill uses a top plus extent, while the grid inverse uses independently multiplied edges.
        var bottom = LayoutRounding.TranslatedEdge(RowEdge(row, intoRow), CellHeight, CellScale, origin);
        return LayoutRounding.RoundPhysical(bottom) > pixel;
    }

    private void PaintRow(ReadOnlySpan<TerminalCell> cells, (int First, int End) columns, bool highlighted,
        float top, float bottom, in PaintContext context,
        long displayedRow, int rowIndex = -1, byte[]? marks = null, CopiedRow copiedRow = default, bool flashHeld = false,
        Color cursorInk = default)
    {
        var hover = HoverForRow(displayedRow);
        Color foreground = TerminalForeground, background = TerminalBackground;
        int end = Math.Min(cells.Length, columns.End);
        for (int column = columns.First; column < end; column++)
        {
            var paint = ReadPaint(column, in cells[column], highlighted, flashHeld, in copiedRow, marks, rowIndex, in hover,
                context.Theme, foreground, background, cursorInk);
            if (paint.Width == 0) { continue; }
            var box = CellPaintBox(column, paint.Width, top);
            PaintCellBackground(context, box, column, bottom, paint.Width, paint.Background);
            if (paint.Width == 1 && column + 1 < cells.Length && IsPrivateGlyph(paint.Text) &&
                cells[column + 1].Text is " " or "\u2002" or "\u2014" &&
                TryPaintExtendedCell(cells, column, highlighted, flashHeld, in copiedRow, marks, rowIndex, in hover,
                    context, box, bottom, in paint, foreground, background, cursorInk))
            {
                column++;
                continue;
            }
            PaintOutputCell(context, box, column, bottom, in paint);
        }
    }

    private OutputCell ReadPaint(int column, in TerminalCell cell, bool highlighted, bool flashHeld, in CopiedRow copiedRow,
        byte[]? marks, int rowIndex, in LinkHit hover, Theme theme, in Color foreground, in Color background, Color cursorInk)
    {
        int mark = rowIndex >= 0 ? _find?.Mark(rowIndex, column) ?? 0 : marks?[column] ?? 0;
        bool flashed = flashHeld && cell.Selected || copiedRow.Matches(column, cell);
        var paint = DescribeOutputCell(in cell, highlighted, flashed, mark, hover.Underlines(cell, column), theme, foreground, background);
        return cursorInk.IsEmpty ? paint : paint with
        {
            Foreground = cursorInk.ToArgb(),
            Background = 0,
            FindUnderline = 0,
            UnderlineColor = 0,
        };
    }

    private bool TryPaintExtendedCell(ReadOnlySpan<TerminalCell> cells, int column, bool highlighted, bool flashHeld,
        in CopiedRow copied, byte[]? marks, int rowIndex, in LinkHit hover, in PaintContext context, RectangleF box, float bottom,
        in OutputCell paint, in Color foreground, in Color background, Color cursorInk)
    {
        if (paint.Text is not { } text || !context.Canvas.HasWideGlyphInk(text, CellFont(paint.Effects), box)) { return false; }
        int follower = column + 1;
        var next = ReadPaint(follower, in cells[follower], highlighted, flashHeld, in copied, marks, rowIndex,
            in hover, context.Theme, foreground, background, cursorInk);
        if (next is not { Width: 1, Text: " " or "\u2002" or "\u2014" }) { return false; }

        var nextBox = CellPaintBox(follower, 1, box.Top);
        PaintCellBackground(context, nextBox, follower, bottom, 1, next.Background);
        var glyph = box;
        // The dash keeps a separate visible run in the borrowed cell. Spaces have no ink to reserve.
        float edge = next.Text == "\u2014" ? nextBox.Left + nextBox.Width * 0.5f : nextBox.Right;
        glyph.Width = edge - box.X;
        PaintOutputCell(context, box, column, bottom, in paint, glyph);
        if (next.Text == "\u2014")
        {
            var dash = RectangleF.FromLTRB(edge, nextBox.Top, nextBox.Right, nextBox.Bottom);
            PaintOutputCell(context, nextBox, follower, bottom, in next, dash);
        }
        else { PaintOutputCell(context, nextBox, follower, bottom, in next); }
        return true;
    }

    private static bool IsPrivateGlyph(string? text) => text is { Length: > 0 } &&
        text[0] >= '\uD800' && Rune.TryGetRuneAt(text, 0, out var rune) &&
        Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.PrivateUse;

    private void PaintCellBackground(in PaintContext context, RectangleF box, int column, float bottom, int width, int argb)
    {
        if (argb == 0) { return; }
        var bounds = TerminalCellRaster.Bounds(column, CellWidth, box.Top, bottom, context.Canvas.PhysicalOrigin,
            context.Canvas.Scale, width);
        context.Canvas.FillPhysicalRectangle(in bounds, Color.FromArgb(argb));
    }

    private void PaintOutputCell(in PaintContext context, RectangleF box, int column, float bottom, in OutputCell paint,
        RectangleF? glyphBox = null)
    {
        if (paint.FindUnderline != 0)
        {
            var underline = new RectangleF(box.X, box.Bottom - 2, box.Width, 2);
            context.Canvas.FillRectangle(underline, Color.FromArgb(paint.FindUnderline));
        }
        if (paint.Text is { } value) { PaintCell(context, box, column, bottom, value, in paint, glyphBox); }
    }

    private Font CellFont(CellEffects effects) =>
        _fonts[((effects & CellEffects.Bold) != 0 ? 1 : 0) | ((effects & CellEffects.Italic) != 0 ? 2 : 0)];

    private void PaintCursorGlyph(in PaintContext context, RectangleF caret, HeldGrid? held, Color cursorInk)
    {
        int row = (int)MathF.Round(caret.Y / CellHeight);
        int column = (int)MathF.Round(caret.X / CellWidth);
        var columns = (Math.Max(0, column - 1), column + 1);
        var contrast = Theme.ReadableInk(cursorInk);
        using var clip = context.Canvas.Clip(caret);
        if (held is not null)
        {
            if ((uint)row >= (uint)held.Rows.Length) { return; }
            var visible = held.Rows[row];
            PaintRow(visible.Cells, columns, visible.Highlighted && !held.SelectionCleared, caret.Y, caret.Bottom, context,
                held.FirstRow + row, marks: visible.FindMarks, cursorInk: contrast);
        }
        else
        {
            int index = _viewportHistory + row;
            var visible = _screen.TimelineRow(index);
            PaintRow(visible.Cells.AsSpan(0, Math.Min(visible.Cells.Length, _screen.Columns)), columns, IsHighlighted(visible),
                caret.Y, caret.Bottom, context, TimelineBase + index, rowIndex: index, cursorInk: contrast);
        }
    }

    private void PaintCell(in PaintContext context, RectangleF box, int column, float bottom,
        string text, in OutputCell paint, RectangleF? glyphBox)
    {
        var ink = Color.FromArgb(paint.Foreground);
        var effects = paint.Effects;
        if ((effects & CellEffects.Faint) != 0) { ink = Color.FromArgb(144, ink); }
        if (glyphBox.HasValue || box.Width != CellWidth ||
            (!_boxDrawing.Paint(context.Canvas, text, column, CellWidth, CellHeight, box.Top, bottom, ink) &&
            !TerminalCellRaster.PaintFill(context.Canvas, text, column, CellWidth, box.Top, bottom, ink) &&
            !_brailleDrawing.Paint(context.Canvas, text, box, ink)))
        {
            context.Canvas.DrawStringFitted(text, CellFont(effects), glyphBox ?? box, ink);
        }
        if ((effects & CellEffects.Underline) != 0)
        {
            var decorationInk = paint.UnderlineColor == 0 ? ink : Color.FromArgb(paint.UnderlineColor);
            if (paint.UnderlineColor != 0 && (effects & CellEffects.Faint) != 0)
            {
                decorationInk = Color.FromArgb(144, decorationInk);
            }
            PaintUnderline(context.Canvas, box, paint.Underline, decorationInk);
        }
        if ((effects & CellEffects.Strike) != 0)
        {
            context.Canvas.FillRectangle(new RectangleF(box.X, StrikeTop(box.Top, box.Height), box.Width, 1), ink);
        }
    }

}
