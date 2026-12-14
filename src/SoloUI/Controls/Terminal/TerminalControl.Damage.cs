using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private readonly List<OutputCell> _gridSnapshot = [];
    private readonly List<OutputRow> _gridSnapshotSources = [];
    private bool _gridSnapshotValid, _gridSnapshotGradient;
    private bool _refreshingOutput;
    private float _gridSnapshotTop;
    private int _gridSnapshotRows;
    private int _gridSnapshotColumns;
    private RectangleF? _gridSnapshotCaret;
    private Theme? _gridSnapshotTheme;
    private Color _gridSnapshotForeground, _gridSnapshotBackground, _gridSnapshotCursorInk;
    private Dictionary<int, Color>? _gridSnapshotColors;

    private void RecordOutputGrid()
    {
        if (!_gridSnapshotValid && _heldGrid is null) { InspectOutputGrid(reportDamage: false); }
    }

    private void RefreshViewportPixels()
    {
        if (_refreshingOutput) { return; }
        _gridSnapshotValid = false;
        if (Surface is not { } surface || !IsVisibleInTree) { return; }
        var damage = Rectangle.Intersect(WindowFrame.ClipOf(this), ProjectChildDeviceBounds(GridBounds));
        if (damage.IsEmpty) { return; }
        surface.AddDamage(damage);
        surface.RequestFrame();
    }

    private void UpdateOutputDamage()
    {
        if (!IsVisibleInTree) { ForgetOutputGrid(); return; }
        if (!_gridSnapshotValid) { RefreshPaint(); return; }
        InspectOutputGrid(reportDamage: true);
    }

    private void ForgetOutputGrid()
    {
        ForgetScrollPaint();
        _scrollText = null;
        _stripGlyphs = null;
        _scrollRows = null;
        _gridSnapshot.Clear();
        _gridSnapshotSources.Clear();
        _gridSnapshotColors = null;
        _gridSnapshotValid = false;
    }

    private void InspectOutputGrid(bool reportDamage)
    {
        if (_heldGrid is not null || Surface is not { } surface || GridBounds.IsEmpty || !IsVisibleInTree) { return; }
        var position = ReadPosition(CellHeight);
        int first = VisibleTimelineStart(position);
        int rows = Math.Min(_screen.TimelineLength - first, (int)MathF.Ceiling((GridBounds.Height + position.IntoRow) / CellHeight));
        int columns = _screen.Columns;
        Color foreground = TerminalForeground, background = TerminalBackground;
        bool gradient = ActiveBackgroundGradient is not null;
        bool backgroundChanged = reportDamage && (background != _gridSnapshotBackground || gradient != _gridSnapshotGradient);
        bool fullGrid = backgroundChanged || reportDamage && (rows != _gridSnapshotRows || columns != _gridSnapshotColumns ||
            position.IntoRow != _gridSnapshotTop);
        var clip = Rectangle.Intersect(WindowFrame.ClipOf(this), ProjectChildDeviceBounds(GridBounds));
        if (fullGrid) { surface.AddDamage(backgroundChanged ? WindowFrame.ClipOf(this) : clip); }

        int count = rows * columns;
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(_gridSnapshot, count);
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(_gridSnapshotSources, rows);
        var snapshot = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_gridSnapshot);
        var sources = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_gridSnapshotSources);
        var theme = EffectiveTheme;
        var colors = PaintColors;
        bool canSkip = reportDamage && !fullGrid && CanSkipOutputRows(theme, foreground, background, colors);
        bool changed = fullGrid;
        for (int index = 0; index < rows; index++)
        {
            int rowIndex = first + index;
            var row = ProjectionRow(rowIndex);
            var source = new OutputRow(row, row.Revision, IsHighlighted(row), HoverForRow(TimelineBase + rowIndex),
                FindCopiedRow(row, rowIndex));
            if (canSkip && source == sources[index]) { continue; }
            sources[index] = source;
            var former = snapshot.Slice(index * columns, columns);
            float top = RowEdge(index, position.IntoRow);
            float bottom = RowEdge(index + 1, position.IntoRow);
            changed |= InspectOutputRow(former, in source, rowIndex, top, bottom, theme, foreground, background, surface, clip,
                reportDamage && !fullGrid);
        }

        changed |= InspectCaretDamage(surface, clip, reportDamage && !fullGrid);
        _gridSnapshotColors = colors;
        _gridSnapshotTop = position.IntoRow;
        _gridSnapshotRows = rows;
        _gridSnapshotColumns = columns;
        _gridSnapshotTheme = theme;
        _gridSnapshotForeground = foreground;
        _gridSnapshotBackground = background;
        _gridSnapshotGradient = gradient;
        _gridSnapshotValid = true;
        if (reportDamage && changed) { surface.RequestFrame(); }
    }

    private bool CanSkipOutputRows(Theme theme, Color foreground, Color background, Dictionary<int, Color> colors) =>
        ReferenceEquals(theme, _gridSnapshotTheme) && foreground == _gridSnapshotForeground && background == _gridSnapshotBackground &&
        ReferenceEquals(colors, _gridSnapshotColors) && _find is not { Visible: true };

    private bool InspectCaretDamage(SurfaceRoot surface, in Rectangle clip, bool reportDamage)
    {
        bool changed = false;
        var caret = OutputCaretDamage();
        var cursorInk = TerminalCursor;
        if (reportDamage && (_gridSnapshotCaret != caret || caret.HasValue && cursorInk != _gridSnapshotCursorInk))
        {
            if (_gridSnapshotCaret is { } old) { surface.AddDamage(Rectangle.Intersect(ProjectChildDeviceBounds(old), clip)); }
            if (caret is { } current) { surface.AddDamage(Rectangle.Intersect(ProjectChildDeviceBounds(current), clip)); }
            changed = true;
        }
        _gridSnapshotCaret = caret;
        _gridSnapshotCursorInk = cursorInk;
        return changed;
    }

    private bool InspectOutputRow(Span<OutputCell> former, in OutputRow source, int rowIndex, float top, float bottom, Theme theme,
        in Color foreground, in Color background, SurfaceRoot surface, in Rectangle clip, bool reportDamage)
    {
        var cells = source.Row.Cells;
        bool changed = false;
        Rectangle run = default;
        bool priorPrivate = false;
        for (int column = 0; column < former.Length; column++)
        {
            var cell = column < cells.Length ? cells[column] : default;
            int mark = _find?.Mark(rowIndex, column) ?? 0;
            var paint = DescribeOutputCell(in cell, source.Highlighted, source.Copied.Matches(column, cell), mark,
                source.Hover.Underlines(cell, column), theme, foreground, background);
            var previous = former[column];
            if (reportDamage && previous != paint)
            {
                var cellBounds = ChangedCellBounds(column, top, bottom, in previous, in paint);
                if (priorPrivate)
                {
                    var prior = ProjectChildDeviceBounds(CellPaintBox(column - 1, 2, top));
                    cellBounds = Rectangle.Union(cellBounds, prior);
                }
                if (run.IsEmpty) { run = cellBounds; }
                else if (cellBounds.Left <= run.Right) { run = Rectangle.Union(run, cellBounds); }
                else
                {
                    changed |= DamageOutputRun(surface, clip, run);
                    run = cellBounds;
                }
            }
            priorPrivate = IsPrivateGlyph(previous.Text) || IsPrivateGlyph(paint.Text);
            former[column] = paint;
        }
        return (!run.IsEmpty && DamageOutputRun(surface, clip, run)) || changed;
    }

    private Rectangle ChangedCellBounds(int column, float top, float bottom, in OutputCell old, in OutputCell current)
    {
        int width = Math.Max(old.Width, current.Width);
        int extended = IsPrivateGlyph(old.Text) || IsPrivateGlyph(current.Text) ? 2 : width;
        var ordinary = ProjectChildDeviceBounds(CellPaintBox(column, Math.Max(width, extended), top));
        if (!PaintsSnappedCell(in old) && !PaintsSnappedCell(in current)) { return ordinary; }
        var origin = LayoutPhysicalOrigin;
        var box = TerminalCellRaster.Bounds(column, CellWidth, top, bottom, new PhysicalPoint(origin.X, origin.Y), CellScale,
            Math.Max(old.Width, current.Width));
        return Rectangle.Union(ordinary, box);
    }

    private static bool PaintsSnappedCell(in OutputCell cell) => cell.Background != 0 ||
        cell.Width == 1 && (TerminalBoxDrawing.Supports(cell.Text) || TerminalCellRaster.IsFill(cell.Text));

    private static bool DamageOutputRun(SurfaceRoot surface, in Rectangle clip, in Rectangle bounds)
    {
        var visible = Rectangle.Intersect(bounds, clip);
        if (visible.Width <= 0 || visible.Height <= 0) { return false; }
        surface.AddDamage(visible);
        return true;
    }

    private RectangleF? OutputCaretDamage()
    {
        if (!IsFocused || ReadVisibleCaret() is not { } caret) { return null; }
        if (_composition.Length == 0) { return CursorPaintBounds(caret); }
        caret.Width = Math.Max(CellWidth, GridBounds.Width - caret.X);
        return caret;
    }

    private readonly record struct OutputCell(string? Text, int Foreground, int Background, int FindUnderline,
        CellEffects Effects, int Width, UnderlineKind Underline = default, int UnderlineColor = 0);

    private readonly record struct OutputRow(TerminalRow Row, ulong Revision, bool Highlighted, LinkHit Hover, CopiedRow Copied);

    private OutputCell DescribeOutputCell(in TerminalCell cell, bool highlighted, bool flashed, int mark, bool link, Theme theme,
        in Color foregroundRole, in Color backgroundRole)
    {
        if (cell.Continuation) { return default; }
        if (cell.HasDefaultStyle && !highlighted && !flashed && mark == 0)
        {
            return cell.Text is null ? default : new(cell.Text, foregroundRole.ToArgb(), 0, 0,
                link ? CellEffects.Underline : CellEffects.None, Math.Max(1, (int)cell.Width));
        }
        return DescribeStyledCell(in cell, flashed || highlighted && cell.Selected, flashed, mark, link, theme, foregroundRole,
            backgroundRole);
    }

    private bool KeepsCellBackground(TerminalColorKind kind, CellEffects effects, bool selected, int mark) =>
        (kind != TerminalColorKind.Default || (effects & CellEffects.Inverse) != 0 || selected || mark != 0) &&
        (DefaultBackgroundOpacityPercent < 100 || ActiveBackgroundGradient is not null);

    private OutputCell DescribeStyledCell(in TerminalCell cell, bool selected, bool flashed, int mark, bool link, Theme theme,
        in Color foregroundRole, in Color backgroundRole)
    {
        var style = cell.Style;
        var foreground = Resolve(style.Foreground, foregroundRole);
        var background = Resolve(style.Background, backgroundRole);
        var effects = style.Effects;
        if ((effects & CellEffects.Inverse) != 0) { (foreground, background) = (background, foreground); }
        if (selected)
        {
            foreground = flashed ? SelectionBackground : SelectionForeground;
            background = flashed ? SelectionForeground : SelectionBackground;
            effects &= ~CellEffects.Faint;
        }
        else if (mark != 0)
        {
            foreground = mark == 2 ? theme.PrimaryForeground : theme.SecondaryForeground;
            background = mark == 2 ? theme.Primary : theme.Secondary;
            effects &= ~CellEffects.Faint;
        }

        bool fillBackground = background != backgroundRole || KeepsCellBackground(style.Background.Kind, effects, selected, mark);
        int fill = fillBackground && background.A != 0 ? background.ToArgb() : 0;
        Color underline = mark == 0 || !selected ? Color.Empty : mark == 2 ? theme.Primary : theme.Ring;
        string? text = (effects & CellEffects.Hidden) == 0 ? cell.Text : null;
        if (text is null && fill == 0 && underline.IsEmpty) { return default; }
        effects &= CellEffects.Bold | CellEffects.Faint | CellEffects.Italic | CellEffects.Underline | CellEffects.Strike;
        if (link) { effects |= CellEffects.Underline; }
        var decoration = text is not null && (effects & CellEffects.Underline) != 0 ? style.Underline : default;
        int ink = decoration.Color.Kind == TerminalColorKind.Default ? 0 : Resolve(decoration.Color, foreground).ToArgb();
        return new(text, text is null ? 0 : foreground.ToArgb(), fill, underline.ToArgb(),
            text is null ? CellEffects.None : effects, Math.Max(1, (int)cell.Width), decoration.Kind, ink);
    }
}
