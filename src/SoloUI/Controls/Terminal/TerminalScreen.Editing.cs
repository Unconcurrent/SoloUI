namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalScreen
{
    internal void EraseDisplay(int mode)
    {
        var buffer = Active;
        switch (mode)
        {
            case 0:
                EraseLine(0);
                EraseRows(buffer.Y + 1, Rows);
                break;
            case 1:
                EraseRows(0, buffer.Y);
                EraseLine(1);
                break;
            case 2:
                EraseRows(0, Rows);
                break;
            case 22:
                if (IsAlternate) { EraseRows(0, Rows); }
                else { ShiftUp(0, Rows - 1, Rows, save: true); }
                break;
            case 3 when !IsAlternate:
                if (SelectionEpoch != 0)
                {
                    foreach (var row in _history.Rows())
                    {
                        RememberDiscardedSelection(row);
                        if (_lostSelection is not null) { break; }
                    }
                }
                _history.Clear();
                break;
        }
    }

    private void EraseRows(int first, int end)
    {
        var buffer = Active;
        for (int index = first; index < end; index++)
        {
            var row = buffer.Lines[index];
            if (SelectionEpoch != 0)
            {
                ClearCells(row, 0, Columns, Style);
                row.Used = 0;
                row.Wrapped = row.Continued = false;
            }
            else { buffer.Lines[index] = BlankRow(); }
        }
    }

    internal void EraseLine(int mode)
    {
        var buffer = Active;
        var row = buffer.Row;
        switch (mode)
        {
            case 0: ClearCells(row, buffer.X, Columns - buffer.X, Style); break;
            case 1: ClearCells(row, 0, buffer.X + 1, Style); break;
            case 2:
                ClearCells(row, 0, Columns, Style);
                row.Continued = false;
                break;
        }
    }

    internal void EraseCells(int count) =>
        ClearCells(Active.Row, CursorColumn, Math.Min(count, Columns - CursorColumn), Style);

    internal void InsertCells(int count)
    {
        int column = CursorColumn;
        var row = Active.Row;
        var cells = row.Cells;
        count = Math.Clamp(count, 0, Columns - column);
        if (count == 0) { return; }
        RememberRowBeforeRewrite(row);
        RememberDiscardedSelection(row, Columns - count, Columns);
        if (cells[column].Continuation) { ClearCells(row, column, 1, Style, captureRedraw: false); }
        Array.Copy(cells, column, cells, column + count, Columns - column - count);
        Array.Fill(cells, TerminalCell.Empty(Style), column, count);
        ReconcileRow(row);
    }

    internal void DeleteCells(int count)
    {
        int column = CursorColumn;
        var row = Active.Row;
        var cells = row.Cells;
        count = Math.Clamp(count, 0, Columns - column);
        if (count == 0) { return; }
        RememberRowBeforeRewrite(row);
        RememberDiscardedSelection(row, column, column + count);
        ClearCells(row, column, count, Style, captureRedraw: false);
        Array.Copy(cells, column + count, cells, column, Columns - column - count);
        Array.Fill(cells, TerminalCell.Empty(Style), Columns - count, count);
        ReconcileRow(row);
    }

    private void ClearCells(TerminalRow row, int first, int count, CellStyle style, bool captureRedraw = true)
    {
        if (count <= 0) { return; }
        var cells = row.Cells;
        int end = first + count;
        if (first > 0 && cells[first].Continuation) { first--; }
        if (end < cells.Length && cells[end].Continuation) { end++; }
        if (captureRedraw) { RememberRowBeforeRewrite(row); }
        var blank = TerminalCell.Empty(style);
        if (HasSelectionMarks(row))
        {
            if (captureRedraw) { BeforeSelectionRewrite(row, first, end); }
            for (int column = first; column < end; column++) { cells[column] = blank with { Marks = cells[column].Marks }; }
        }
        else { Array.Fill(cells, blank, first, end - first); }
        row.Revision++;
        if (end >= row.Used)
        {
            row.Used = first;
            while (row.Used > 0 && cells[row.Used - 1].Blank && cells[row.Used - 1].Style == default) { row.Used--; }
            if (style.Background.Kind != TerminalColorKind.Default) { row.Used = end; }
        }
    }

    private static void ReconcileRow(TerminalRow row)
    {
        row.Revision++;
        var cells = row.Cells;
        for (int column = 0; column < cells.Length; column++)
        {
            if (cells[column].Width == 2 && (column + 1 == cells.Length || !cells[column + 1].Continuation) ||
                cells[column].Continuation && (column == 0 || cells[column - 1].Width != 2))
            {
                cells[column] = TerminalCell.Empty(cells[column].Style) with { Marks = cells[column].Marks };
            }
        }
        row.Used = cells.Length;
        while (row.Used > 0 && cells[row.Used - 1].Blank && cells[row.Used - 1].Style == default) { row.Used--; }
    }

    internal int Resize(int columns, int rows, int scroll = 0, bool preserveLiveOrigin = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        int previous = Columns;
        if (columns == previous && rows == Rows) { return scroll; }
        if (SelectionEpoch != 0) { _lostSelection ??= ReadMarkedRange() ?? _selectionRange; }
        _selectionFrame = null;
        ReleaseRedrawRows();
        int viewport = scroll == 0 ? -1 : Math.Max(0, _history.Count - _primaryPresentationPadding - scroll);
        bool keepEnd = KeepPrimaryEndOnResize();
        _primary = ReflowPrimary(columns, rows, viewport, keepEnd, preserveLiveOrigin, out int reflowed);
        var last = _primary.Lines[^1];
        _primaryResizeAnchor = new(_primary.Y, last, last.Revision, keepEnd);
        int adjusted = viewport < 0 ? 0 : Math.Max(0, _history.Count - _primaryPresentationPadding - reflowed);
        if (_alternate is { } alt)
        {
            // DEC 1049 saved the parked primary cursor. Its new location was resolved by primary reflow.
            if (_alternateSavedPrimaryCursor && _primary.Saved is { } saved)
            {
                _primary.Saved = saved with { X = _primary.X, Y = _primary.Y, Wrap = _primary.PendingWrap };
            }
            _alternate = ResizeAlternate(alt, columns, rows);
        }
        _tabs.RemoveWhere(column => column >= columns);
        if (columns > previous) { SetDefaultTabs(previous, columns); }
        PublishSelection();
        return adjusted;
    }

    private static Buffer ResizeAlternate(Buffer old, int columns, int rows)
    {
        var resized = new Buffer(columns, rows);
        int first = Math.Max(0, old.Y - rows + 1);
        int length = Math.Min(rows, old.Lines.Length - first);
        for (int row = 0; row < length; row++)
        {
            var from = old.Lines[first + row];
            var to = resized.Lines[row];
            Array.Copy(from.Cells, to.Cells, Math.Min(columns, old.Columns));
            to.Wrapped = from.Wrapped;
            to.Continued = from.Continued;
            to.SelectionEpoch = from.SelectionEpoch;
            to.SelectedBreak = from.SelectedBreak;
            to.SelectionAnchorBoundary = from.SelectionAnchorBoundary is { } anchor ? Math.Min(anchor, columns) : null;
            to.SelectionExtentBoundary = from.SelectionExtentBoundary is { } extent ? Math.Min(extent, columns) : null;
            ReconcileRow(to);
        }
        resized.X = Math.Min(old.X, columns - 1);
        resized.Y = old.Y - first;
        resized.Saved = old.Saved;
        resized.SelectionEpoch = old.SelectionEpoch;
        resized.SelectionOwner = old.SelectionOwner;
        return resized;
    }
}
