using System.Text;

namespace SoloUI.Controls.Terminal;

internal readonly record struct TerminalPoint(int Row, int Column, bool Boundary = false);

internal sealed partial class TerminalScreen
{
    private long _selectionEpoch, _selectionProjection;
    private SelectionRange _selectionRange;
    private SelectionFrame? _selectionFrame;
    private SelectionRange? _lostSelection;
    private bool _selectionReversed;
    internal long SelectionEpoch { get; private set; }

    internal void Select(int firstRow, int firstColumn, int lastRow, int lastColumn,
        TerminalPoint? anchor = null, TerminalPoint? extent = null, bool lastIsBoundary = false)
    {
        SelectionEpoch = ++_selectionEpoch;
        if (IsAlternate) { _primary.SelectionEpoch = 0; }
        _selectionFrame = null;
        _lostSelection = null;
        ReleaseRedrawRows();
        _selectionReversed = anchor is { } start && extent is { } end &&
            (start.Row > end.Row || start.Row == end.Row && start.Column > end.Column);
        ProjectSelection(new(firstRow, firstColumn, lastRow, lastColumn - (lastIsBoundary ? 1 : 0)), anchor, extent);
    }

    private void ProjectSelection(SelectionRange range, TerminalPoint? anchor = null, TerminalPoint? extent = null,
        bool keepBlankCells = false)
    {
        long projection = Active.SelectionEpoch = ++_selectionProjection;
        Active.SelectionOwner = SelectionEpoch;
        range = _selectionRange = range.Clip(TimelineLength, Columns);
        for (int index = range.FirstRow; index <= range.LastRow; index++)
        {
            var row = TimelineRow(index);
            int end = row.Used;
            if (keepBlankCells)
            {
                if (index == range.LastRow) { end = Math.Max(end, range.LastColumn + 1); }
                else if (end == 0) { end = Columns; }
                else if (index == range.FirstRow) { end = Math.Max(end, Math.Min(Columns, range.FirstColumn + 1)); }
            }
            int first = index == range.FirstRow ? Math.Min(range.FirstColumn, end) : 0;
            int last = index == range.LastRow ? Math.Min(range.LastColumn + 1, end) : end;
            if (first < Columns && row.Cells[first].Continuation) { first--; }
            if (last < Columns && row.Cells[last].Continuation) { last++; }
            row.SelectionEpoch = projection;
            row.Revision++;
            row.SelectedBreak = index != range.LastRow && !row.Wrapped;
            row.SelectionAnchorBoundary = BoundaryColumn(index, anchor);
            row.SelectionExtentBoundary = BoundaryColumn(index, extent);
            int anchorColumn = PointColumn(row, index, anchor);
            int extentColumn = PointColumn(row, index, extent);
            for (int column = 0; column < Columns; column++)
            {
                var marks = column >= first && column < last ? SelectionMarks.Text : SelectionMarks.None;
                if (column == anchorColumn) { marks |= SelectionMarks.Anchor; }
                if (column == extentColumn) { marks |= SelectionMarks.Extent; }
                row.Cells[column] = row.Cells[column] with { Marks = marks };
            }
        }
    }

    // Blank-area endpoints belong to the row at a boundary, independent of its selected glyphs.
    private static int? BoundaryColumn(int index, TerminalPoint? point) =>
        point is { Boundary: true } value && value.Row == index ? value.Column : null;

    private static int PointColumn(TerminalRow row, int index, TerminalPoint? point)
    {
        if (point is not { Boundary: false } value || value.Row != index || (uint)value.Column >= (uint)row.Cells.Length) { return -1; }
        return row.Cells[value.Column].Continuation ? value.Column - 1 : value.Column;
    }

    internal (TerminalPoint? Anchor, TerminalPoint? Extent) SelectionEndpoints()
    {
        TerminalPoint? anchor = null;
        TerminalPoint? extent = null;
        long epoch = Active.SelectionEpoch;
        if (epoch == 0) { return default; }
        for (int index = 0; index < TimelineLength && (anchor is null || extent is null); index++)
        {
            var row = TimelineRow(index);
            if (row.SelectionEpoch != epoch) { continue; }
            if (row.SelectionAnchorBoundary is { } anchorColumn) { anchor = new(index, anchorColumn, Boundary: true); }
            if (row.SelectionExtentBoundary is { } extentColumn) { extent = new(index, extentColumn, Boundary: true); }
            for (int column = 0; column < row.Cells.Length; column++)
            {
                var marks = row.Cells[column].Marks;
                if ((marks & SelectionMarks.Anchor) != 0) { anchor = new(index, column); }
                if ((marks & SelectionMarks.Extent) != 0) { extent = new(index, column); }
            }
        }
        if ((anchor is null || extent is null) && ReadMarkedRange() is { } range)
        {
            var first = new TerminalPoint(range.FirstRow, range.FirstColumn);
            var last = new TerminalPoint(range.LastRow, range.LastColumn);
            anchor ??= _selectionReversed ? last : first;
            extent ??= _selectionReversed ? first : last;
        }
        return (anchor, extent);
    }

    internal void ClearSelection()
    {
        SelectionEpoch = 0;
        _primary.SelectionEpoch = 0;
        if (_alternate is { } alternate) { alternate.SelectionEpoch = 0; }
        _selectionFrame = null;
        _lostSelection = null;
        ReleaseRedrawRows();
    }

    internal void ClearCopiedSelection(long epoch)
    {
        if (SelectionEpoch == epoch) { ClearSelection(); }
    }

    internal bool HasSelectionMarks(TerminalRow row) => Active.SelectionEpoch != 0 && row.SelectionEpoch == Active.SelectionEpoch;

    internal bool IsSelected(TerminalRow row, TerminalCell cell) =>
        HasSelectionMarks(row) && cell.Selected;

    private SelectionMarks ReplacementMarks(TerminalRow row, int column, int width)
    {
        if (!HasSelectionMarks(row)) { return SelectionMarks.None; }

        var first = row.Cells[column];
        if (first.Width == width) { return first.Marks; }

        return width == 1 ? first.Marks : first.Marks | row.Cells[column + 1].Marks;
    }

    internal string? CopySelection()
    {
        long epoch = Active.SelectionEpoch;
        if (epoch == 0) { return null; }
        StringBuilder? text = null;
        int breaks = 0;
        for (int index = 0; index < TimelineLength; index++)
        {
            var row = TimelineRow(index);
            if (row.SelectionEpoch != epoch) { continue; }
            foreach (var cell in row.Cells)
            {
                if (!cell.Selected || cell.Continuation) { continue; }
                text ??= new StringBuilder();
                if (breaks != 0)
                {
                    _ = text.Append('\n', breaks);
                    breaks = 0;
                }
                _ = text.Append(cell.Text ?? " ");
            }
            if (row.SelectedBreak && !row.Wrapped && text is not null) { breaks++; }
        }
        return text?.ToString();
    }

    private readonly record struct SelectionRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn)
    {
        internal SelectionRange Clip(int rows, int columns) => new(
            Math.Clamp(FirstRow, 0, rows - 1), Math.Clamp(FirstColumn, 0, columns),
            Math.Clamp(LastRow, 0, rows - 1), Math.Clamp(LastColumn, -1, columns - 1));

        internal SelectionRange Move(int rows, int columns) =>
            new(FirstRow + rows, FirstColumn + columns, LastRow + rows, LastColumn + columns);
    }
}
