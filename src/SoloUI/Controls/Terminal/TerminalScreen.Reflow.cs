using System.Text;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalScreen
{
    private PrimaryResizeAnchor? _primaryResizeAnchor;
    private int _primaryPresentationPadding;

    internal int LiveViewportStart => IsAlternate ? 0 : _history.Count - _primaryPresentationPadding;

    internal void UpdateLiveViewportStart()
    {
        if (IsAlternate || _primaryPresentationPadding == 0) { return; }
        int last = _primary.Lines.Length - 1;
        int formerEnd = last - _primaryPresentationPadding;
        while (last > formerEnd && last > _primary.Y && IsUnanchoredSpaceRow(_primary.Lines[last], _primary.SelectionEpoch))
        {
            last--;
        }
        _primaryPresentationPadding = _primary.Lines.Length - 1 - last;
    }

    private bool KeepPrimaryEndOnResize()
    {
        // A sparse screen can reach the bottom by wrapping during a resize. Only subsequent output or
        // cursor movement that changes its end geometry can turn that into a full live screen.
        var last = _primary.Lines[^1];
        return _primaryResizeAnchor is { } previous && previous.CursorRow == _primary.Y &&
            previous.LastRow == last && previous.Revision == last.Revision ? previous.KeepEnd : IsFullPrimaryEnd(_primary);
    }

    private readonly record struct PrimaryResizeAnchor(int CursorRow, TerminalRow LastRow, ulong Revision, bool KeepEnd);

    private Buffer ReflowPrimary(int columns, int rows, int viewport, bool keepEnd, bool preserveLiveOrigin, out int reflowed)
    {
        int previousPadding = _primaryPresentationPadding;
        _primaryPresentationPadding = 0;
        if (columns == _primary.Columns)
        {
            return ResizePrimaryHeight(rows, viewport, keepEnd, preserveLiveOrigin, previousPadding, out reflowed);
        }
        var old = _primary;
        var layout = new Reflow(columns, rows, _history.Capacity, old.SelectionEpoch);
        int position = 0;
        foreach (var line in _history.Rows()) { layout.Append(line, null, position++ == viewport); }
        if (preserveLiveOrigin) { layout.KeepLiveStart(); }
        int last = old.Lines.Length - 1;
        while (last > old.Y && old.Lines[last].Used == 0 && IsUnanchoredSpaceRow(old.Lines[last], old.SelectionEpoch))
        {
            last--;
        }
        // Reflow the literal spaces, but keep trailing space rows below the cursor from pulling the viewport down.
        int anchor = last;
        while (anchor > old.Y && !old.Lines[anchor - 1].Wrapped && IsUnanchoredSpaceRow(old.Lines[anchor], old.SelectionEpoch))
        {
            anchor--;
        }
        for (int row = 0; row <= last && !layout.Complete; row++)
        {
            layout.Append(old.Lines[row], row == old.Y ? old.X + (old.PendingWrap ? 1 : 0) : null, watch: false);
            if (row == anchor && anchor < last) { layout.AnchorViewport(); }
        }
        layout.Finish();
        _history.Clear();
        var resized = new Buffer(columns, rows);
        int first = layout.ViewportStart;
        for (int row = layout.FirstRetained; row < first; row++) { _ = _history.Append(layout.RowAt(row)); }
        int copy = Math.Min(rows, layout.TotalRows - first);
        // The translating console addresses its own live rows. A full end still follows the viewport,
        // without adding history or synthetic rows to the addresses visible to the parser.
        int prepend = keepEnd && !preserveLiveOrigin ? rows - copy : 0;
        if (keepEnd && preserveLiveOrigin) { _primaryPresentationPadding = rows - copy; }
        for (int row = 0; row < copy; row++) { resized.Lines[prepend + row] = layout.RowAt(first + row); }
        resized.Y = layout.Cursor.Row - first + prepend;
        resized.X = Math.Min(columns - 1, layout.Cursor.Column);
        resized.PendingWrap = layout.Cursor.Column == columns;
        resized.Saved = old.Saved;
        resized.SelectionEpoch = old.SelectionEpoch;
        resized.SelectionOwner = old.SelectionOwner;
        reflowed = Math.Max(0, layout.WatchedRow - (first - _history.Count));
        return resized;
    }

    private static bool IsFullPrimaryEnd(Buffer screen) =>
        screen.Y == screen.Lines.Length - 1 || !IsUnanchoredSpaceRow(screen.Lines[^1], screen.SelectionEpoch);

    private static bool IsUnanchoredSpaceRow(TerminalRow row, long selection)
    {
        if (row.Wrapped || selection != 0 && row.SelectionEpoch == selection) { return false; }
        foreach (var cell in row.Cells.AsSpan(0, row.Used))
        {
            if (cell.Text is not (null or " ") || cell.Style != default || cell.Link is not null) { return false; }
        }
        return true;
    }

    private Buffer ResizePrimaryHeight(int rows, int viewport, bool keepEnd, bool preserveLiveOrigin,
        int previousPadding, out int reflowed)
    {
        var old = _primary;
        var resized = new Buffer(old.Columns, rows);
        int oldRows = old.Lines.Length;
        int last = oldRows - 1;
        while (last > old.Y && IsUnanchoredSpaceRow(old.Lines[last], old.SelectionEpoch)) { last--; }
        int first = Math.Clamp(last - rows + 1, 0, old.Y);
        int previousHistory = _history.Count;
        for (int index = 0; index < first; index++) { _ = _history.Append(old.Lines[index]); }

        // Keep a full live screen at the bottom. A sparse screen still grows into its blank tail.
        int prepend = keepEnd && !preserveLiveOrigin ? Math.Max(0, rows - oldRows) : 0;
        int restore = Math.Min(prepend, _history.Count);
        for (int index = prepend - 1; index >= prepend - restore; index--)
        {
            resized.Lines[index] = _history.RemoveLast() ?? throw new InvalidOperationException("The resize history row is absent.");
        }

        LinesScrolled += first - prepend;
        int copy = Math.Min(rows - prepend, oldRows - first);
        Array.Copy(old.Lines, first, resized.Lines, prepend, copy);
        resized.X = old.X;
        resized.Y = old.Y - first + prepend;
        resized.PendingWrap = old.PendingWrap;
        resized.Saved = old.Saved;
        resized.SelectionEpoch = old.SelectionEpoch;
        resized.SelectionOwner = old.SelectionOwner;
        if (keepEnd && (preserveLiveOrigin || previousPadding != 0))
        {
            int end = Math.Min(rows - 1, last - first + prepend);
            _primaryPresentationPadding = rows - 1 - end;
        }
        int evicted = previousHistory + first - restore - _history.Count;
        reflowed = Math.Max(0, viewport - evicted + prepend - restore);
        return resized;
    }

    private sealed class Reflow(int columns, int rows, int historyLimit, long selection)
    {
        private readonly TerminalHistory _lines = new(historyLimit + rows);
        internal (int Row, int Column) Cursor { get; private set; } = (-1, 0);
        internal int TotalRows { get; private set; }
        internal int WatchedRow { get; private set; } = -1;
        internal int FirstRetained => TotalRows - _lines.Count;
        internal int ViewportStart => _viewportStart ?? Math.Min(Cursor.Row, Math.Max(_liveStart, TotalRows - rows));
        internal bool Complete => Cursor.Row >= 0 && TotalRows - (_viewportStart ?? Cursor.Row) >= rows;
        internal TerminalRow RowAt(int index) => _lines[index - FirstRetained];
        private TerminalRow _row = new(columns);
        private int _column;
        private int? _viewportStart;
        private int _liveStart;

        internal void KeepLiveStart() => _liveStart = TotalRows + (_column == columns ? 1 : 0);

        // Stop at the anchored end before the ring can recycle any of its visible rows.
        internal void AnchorViewport() => _viewportStart = ViewportStart;

        internal void Append(TerminalRow source, int? cursor, bool watch)
        {
            if (TotalRows == 0 && _column == 0) { _row.Continued = source.Continued; }
            bool marked = selection != 0 && source.SelectionEpoch == selection;
            int end = Math.Max(source.Used, cursor.GetValueOrDefault());
            for (int index = 0; index < end; index++)
            {
                var cell = source.Cells[index];
                if (cell.Continuation)
                {
                    if (index == cursor) { Cursor = (TotalRows, _column - 1); }
                    continue;
                }
                int width = CellWidth(cell);
                if (_column + width > columns) { Flush(wrapped: true); }
                if (Complete) { return; }
                if (watch && WatchedRow < 0) { WatchedRow = TotalRows; }
                if (index == cursor) { Cursor = (TotalRows, _column); }
                if (marked) { MapSelectionBoundary(source, index); }
                var marks = marked ? cell.Marks : SelectionMarks.None;
                if (marks != SelectionMarks.None) { _row.SelectionEpoch = selection; }
                _row.Cells[_column] = cell with { Width = (byte)width, Marks = marks };
                if (width == 2)
                {
                    _row.Cells[_column + 1] = new(string.Empty, cell.Style, 0, cell.Annotation, marks & SelectionMarks.Text);
                }
                _column += width;
            }
            if (watch && WatchedRow < 0) { WatchedRow = TotalRows; }
            if (cursor == end) { Cursor = (TotalRows, _column); }
            if (marked)
            {
                MapSelectionBoundary(source, end, endOfRow: true);
                ProjectBlankSelection(source, end);
            }
            if (!source.Wrapped)
            {
                if (marked && source.SelectedBreak)
                {
                    _row.SelectionEpoch = selection;
                    _row.SelectedBreak = true;
                }
                Flush(wrapped: false);
            }
        }

        private void ProjectBlankSelection(TerminalRow source, int end)
        {
            int count = Math.Min(source.Cells.Length - end, columns - _column);
            for (int offset = 0; offset < count; offset++)
            {
                var marks = source.Cells[end + offset].Marks;
                if (marks == SelectionMarks.None) { continue; }
                _row.SelectionEpoch = selection;
                int target = _column + offset;
                _row.Cells[target] = _row.Cells[target] with { Marks = marks };
            }
        }

        private void MapSelectionBoundary(TerminalRow source, int index, bool endOfRow = false)
        {
            if (source.SelectionAnchorBoundary is { } anchor && (anchor == index || endOfRow && anchor > index))
            {
                _row.SelectionEpoch = selection;
                _row.SelectionAnchorBoundary = _column;
            }
            if (source.SelectionExtentBoundary is { } extent && (extent == index || endOfRow && extent > index))
            {
                _row.SelectionEpoch = selection;
                _row.SelectionExtentBoundary = _column;
            }
        }

        private int CellWidth(TerminalCell cell)
        {
            if (columns == 1 || cell.Text is not { Length: > 0 } text) { return 1; }
            return Math.Max(cell.Width, TerminalWidth.Of(Rune.GetRuneAt(text, 0)));
        }

        internal void Finish()
        {
            if (!Complete && (_column != 0 || TotalRows == 0)) { Flush(wrapped: false); }
        }

        private void Flush(bool wrapped)
        {
            _row.Wrapped = wrapped;
            _row.Used = _column;
            _row = _lines.Append(_row) ?? new TerminalRow(columns);
            TotalRows++;
            if (_row.Used != 0 || _row.SelectionEpoch != 0) { Array.Clear(_row.Cells); }
            _row.Continued = wrapped;
            _row.SelectionEpoch = 0;
            _row.SelectedBreak = false;
            _row.SelectionAnchorBoundary = _row.SelectionExtentBoundary = null;
            _column = 0;
        }
    }
}
