using System.Buffers;
using System.Globalization;
using System.Text;

namespace SoloUI.Controls.Terminal;

internal sealed class TerminalRow(int columns)
{
    internal TerminalCell[] Cells { get; } = new TerminalCell[columns];
    internal bool Wrapped { get; set; }
    internal bool Continued { get; set; }
    internal int Used { get; set; }
    internal long SelectionEpoch { get; set; }
    internal bool SelectedBreak { get; set; }
    internal int? SelectionAnchorBoundary { get; set; }
    internal int? SelectionExtentBoundary { get; set; }
    internal long SelectionRedrawVersion { get; set; }
    internal ulong Revision { get; set; }

    private ulong _asciiStripRevision;
    private bool? _asciiStrip;

    internal bool CanPaintAsciiStrip
    {
        get
        {
            if (_asciiStrip is { } cached && _asciiStripRevision == Revision) { return cached; }
            bool eligible = true;
            foreach (ref readonly var cell in Cells.AsSpan())
            {
                if (!cell.HasDefaultStyle || cell.Text is { } text &&
                    (cell.Width != 1 || text.Length != 1 || text[0] is < ' ' or > '~'))
                {
                    eligible = false;
                    break;
                }
            }
            _asciiStripRevision = Revision;
            _asciiStrip = eligible;
            return eligible;
        }
    }

    internal string PlainText(int start, int length)
    {
        var text = new StringBuilder(length);
        foreach (var cell in Cells.AsSpan(start, length))
        {
            if (!cell.Continuation) { _ = text.Append(cell.Text ?? " "); }
        }
        return text.ToString();
    }
}

internal sealed partial class TerminalScreen
{
    private readonly TerminalHistory _history;
    private Buffer _primary;
    private Buffer? _alternate;
    private bool _alternateSavedPrimaryCursor;
    private Buffer Active => _alternate ?? _primary;
    private readonly HashSet<int> _tabs = [];

    internal TerminalScreen(int columns, int rows, int historyLimit = 10_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        ArgumentOutOfRangeException.ThrowIfNegative(historyLimit);
        _history = new TerminalHistory(historyLimit);
        _primary = new Buffer(columns, rows);
        SetDefaultTabs(0, columns);
    }

    internal int Columns => Active.Columns;
    internal int Rows => Active.Lines.Length;
    internal int CursorColumn => Active.X;
    internal int CursorRow => Active.Y;
    internal int ReplyCursorRow => Active.Y - (Origin ? Active.Top : 0);
    internal int HistoryCount => IsAlternate ? 0 : _history.Count;
    internal bool IsAlternate => _alternate is not null;
    internal Action<bool>? AlternateChanged { get; set; }
    internal bool AutoWrap { get; set; } = true;
    internal bool Origin { get; set; }
    internal bool Insert { get; set; }
    private CellStyle _style;
    private string? _link;
    private string? _outputDirectory;
    private object? _annotation;

    internal CellStyle Style
    {
        get => _style;
        set
        {
            if (_style.Underline != value.Underline) { _annotation = TerminalCell.Annotate(_link, value.Underline, _outputDirectory); }
            _style = value;
        }
    }

    internal string? Link
    {
        get => _link;
        set
        {
            if (_link == value) { return; }
            _link = value;
            _annotation = TerminalCell.Annotate(value, _style.Underline, _outputDirectory);
        }
    }
    internal string? OutputDirectory
    {
        get => _outputDirectory;
        set
        {
            if (_outputDirectory == value) { return; }
            _outputDirectory = value;
            _annotation = TerminalCell.Annotate(_link, _style.Underline, value);
        }
    }

    internal IReadOnlyList<TerminalRow> VisibleRows => Active.Lines;
    internal IEnumerable<TerminalRow> History => IsAlternate ? [] : _history.Rows();
    internal int TimelineLength => HistoryCount + Rows;
    internal TerminalRow TimelineRow(int index) => index < HistoryCount ? _history[index] : Active.Lines[index - HistoryCount];
    internal long LinesScrolled { get; private set; }
    private static readonly string[] _ascii = Enumerable.Range(0, 128).Select(value => ((char)value).ToString()).ToArray();

    internal void Put(Rune rune)
    {
        int width = TerminalWidth.Of(rune);
        if (!rune.IsAscii && AppendCluster(rune)) { return; }
        if (width == 0) { return; }
        if (width > Columns) { width = Columns; }
        var buffer = Active;
        if (buffer.PendingWrap || buffer.X + width > Columns)
        {
            if (!AutoWrap)
            {
                buffer.X = Columns - width;
            }
            else
            {
                WrapToNextRow(buffer);
            }
        }
        var row = buffer.Row;
        if (Insert) { InsertCells(width); }
        string text = rune.IsAscii ? _ascii[rune.Value] : rune.ToString();
        var marks = ReplacementMarks(row, buffer.X, width);
        ClearCells(row, buffer.X, width, Style, captureRedraw: row.Cells[buffer.X].Text != text || row.Cells[buffer.X].Width != width);
        row.Cells[buffer.X] = new(text, Style, (byte)width, _annotation, marks);
        if (width == 2) { row.Cells[buffer.X + 1] = new(string.Empty, Style, 0, _annotation, marks & SelectionMarks.Text); }
        row.Used = Math.Max(row.Used, buffer.X + width);
        buffer.PendingWrap = buffer.X + width == Columns;
        buffer.X = Math.Min(Columns - 1, buffer.X + width);
    }

    internal void PutAscii(ReadOnlySpan<byte> bytes)
    {
        if (Insert || !AutoWrap)
        {
            foreach (byte value in bytes) { Put(new Rune(value)); }
            return;
        }

        var buffer = Active;
        var template = new TerminalCell(null, Style, 1, _annotation, SelectionMarks.None);
        while (!bytes.IsEmpty)
        {
            if (buffer.PendingWrap)
            {
                WrapToNextRow(buffer);
            }
            var row = buffer.Row;
            // Keep overwrites and writes over selected blank cells on the ordinary cell path.
            if (buffer.X < row.Used || HasSelectionMarks(row))
            {
                Put(new Rune(bytes[0]));
                bytes = bytes[1..];
                continue;
            }
            int count = Math.Min(bytes.Length, Columns - buffer.X);
            RememberRowBeforeRewrite(row);
            var destination = row.Cells.AsSpan(buffer.X, count);
            for (int i = 0; i < count; i++) { destination[i] = template with { Text = _ascii[bytes[i]] }; }
            row.Revision++;
            row.Used = buffer.X + count;
            buffer.PendingWrap = row.Used == Columns;
            buffer.X = Math.Min(Columns - 1, row.Used);
            bytes = bytes[count..];
        }
    }

    private void WrapToNextRow(Buffer buffer)
    {
        buffer.Row.Wrapped = true;
        buffer.X = 0;
        Index();
        buffer.Row.Continued = true;
    }

    private bool AppendCluster(Rune rune)
    {
        var buffer = Active;
        int previous = buffer.PendingWrap ? buffer.X : buffer.X - 1;
        if (previous < 0) { return false; }
        var row = buffer.Row;
        if (row.Cells[previous].Continuation) { previous--; }
        if (previous < 0 || row.Cells[previous].Text is not { } text) { return false; }
        var combined = string.Concat(text, rune.ToString());
        if (StringInfo.GetNextTextElementLength(combined.AsSpan()) != combined.Length) { return false; }
        RememberRowBeforeRewrite(row);
        BeforeSelectionRewrite(row, previous, previous + row.Cells[previous].Width);
        row.Cells[previous] = row.Cells[previous] with { Text = combined };
        row.Revision++;
        return true;
    }

    internal void CursorTo(int row, int column)
    {
        var buffer = Active;
        int start = Origin ? buffer.Top : 0;
        int end = Origin ? buffer.Bottom : Rows - 1;
        SetCursor(Math.Clamp(start + row, start, end), column);
    }

    internal void Move(int rows, int columns)
    {
        var buffer = Active;
        int top = buffer.Y >= buffer.Top && buffer.Y <= buffer.Bottom ? buffer.Top : 0;
        int bottom = buffer.Y >= buffer.Top && buffer.Y <= buffer.Bottom ? buffer.Bottom : Rows - 1;
        SetCursor(Math.Clamp(buffer.Y + rows, top, bottom), buffer.X + columns);
    }

    internal void CarriageReturn() => SetCursor(Active.Y, 0);
    internal void Backspace() => Move(0, -1);
    internal void SetColumn(int column) => SetCursor(Active.Y, column);
    internal void SetRow(int row) => CursorTo(row, Active.X);

    private void SetCursor(int row, int column)
    {
        var buffer = Active;
        buffer.Y = row;
        buffer.X = Math.Clamp(column, 0, Columns - 1);
        buffer.PendingWrap = false;
    }

    internal void Index()
    {
        var buffer = Active;
        buffer.PendingWrap = false;
        if (buffer.Y == buffer.Bottom) { ScrollUp(1); }
        else if (buffer.Y < Rows - 1) { buffer.Y++; }
    }

    internal void ReverseIndex()
    {
        var buffer = Active;
        buffer.PendingWrap = false;
        if (buffer.Y == buffer.Top) { ScrollDown(1); }
        else if (buffer.Y > 0) { buffer.Y--; }
    }

    internal void SetMargins(int top, int bottom)
    {
        if (top < 0 || top >= bottom || bottom >= Rows) { return; }
        Active.Top = top;
        Active.Bottom = bottom;
        CursorTo(0, 0);
    }

    internal void ScrollUp(int count) => ShiftUp(Active.Top, Active.Bottom, count, true);
    internal void ScrollDown(int count) => ShiftDown(Active.Top, Active.Bottom, count);
    internal void Unscroll(int count) =>
        ShiftDown(Active.Top, Active.Bottom, count, restoreHistory: !IsAlternate && Active.Top == 0);
    internal void InsertLines(int count)
    {
        if (Active.Y >= Active.Top && Active.Y <= Active.Bottom) { ShiftDown(Active.Y, Active.Bottom, count); }
    }

    internal void DeleteLines(int count)
    {
        if (Active.Y >= Active.Top && Active.Y <= Active.Bottom) { ShiftUp(Active.Y, Active.Bottom, count, false); }
    }

    private void ShiftUp(int top, int bottom, int count, bool save)
    {
        count = Math.Clamp(count, 0, bottom - top + 1);
        if (count == 0) { return; }
        var lines = Active.Lines;
        bool remember = save && !IsAlternate && top == 0;
        if (count == 1)
        {
            var retired = lines[top];
            var recycledRow = RetireShiftedRow(retired, remember);
            if (remember) { LinesScrolled++; }
            Array.Copy(lines, top + 1, lines, top, bottom - top);
            lines[bottom] = BlankRow(recycledRow);
            return;
        }
        var recycled = ArrayPool<TerminalRow?>.Shared.Rent(count);
        try
        {
            for (int index = 0; index < count; index++)
            {
                recycled[index] = RetireShiftedRow(lines[top + index], remember);
            }
            if (remember) { LinesScrolled += count; }
            Array.Copy(lines, top + count, lines, top, bottom - top + 1 - count);
            for (int index = 0; index < count; index++) { lines[bottom - count + 1 + index] = BlankRow(recycled[index]); }
        }
        finally { ArrayPool<TerminalRow?>.Shared.Return(recycled, clearArray: true); }
    }

    private TerminalRow? RetireShiftedRow(TerminalRow row, bool remember)
    {
        ForgetRowBeforeRewrite(row);
        if (!remember || _history.Capacity == 0) { RememberDiscardedSelection(row); }
        else if (_history.Count == _history.Capacity) { RememberDiscardedSelection(_history[0]); }
        return remember ? _history.Append(row) : row;
    }

    private void ShiftDown(int top, int bottom, int count, bool restoreHistory = false)
    {
        count = Math.Clamp(count, 0, bottom - top + 1);
        var lines = Active.Lines;
        for (int index = bottom - count + 1; index <= bottom; index++)
        {
            ForgetRowBeforeRewrite(lines[index]);
            RememberDiscardedSelection(lines[index]);
        }
        Array.Copy(lines, top, lines, top + count, bottom - top + 1 - count);
        for (int index = top + count - 1; index >= top; index--)
        {
            if (restoreHistory && _history.RemoveLast() is { } row)
            {
                lines[index] = row;
                LinesScrolled--;
            }
            else { lines[index] = BlankRow(); }
        }
    }

    private TerminalRow BlankRow(TerminalRow? reused = null)
    {
        var row = reused is { Cells.Length: var width } && width == Columns ? reused : new TerminalRow(Columns);
        row.Used = 0;
        row.Wrapped = row.Continued = false;
        row.SelectionEpoch = 0;
        row.Revision++;
        row.SelectedBreak = false;
        row.SelectionAnchorBoundary = row.SelectionExtentBoundary = null;
        if (Style.Background.Kind != TerminalColorKind.Default) { Array.Fill(row.Cells, TerminalCell.Empty(Style)); }
        else { Array.Clear(row.Cells); }
        return row;
    }

    internal void SaveCursor()
    {
        var buffer = Active;
        buffer.Saved = new CursorState(buffer.X, buffer.Y, buffer.PendingWrap, Style, Origin, AutoWrap);
    }

    internal void RestoreCursor()
    {
        var buffer = Active;
        if (buffer.Saved is not { } state) { return; }
        SetCursor(Math.Min(Rows - 1, state.Y), state.X);
        buffer.PendingWrap = state.Wrap && buffer.X == Columns - 1;
        Style = state.Style;
        Origin = state.Origin;
        AutoWrap = state.AutoWrap;
    }

    internal void Alternate(bool enabled, bool preserveCursor)
    {
        if (enabled == IsAlternate) { return; }
        var selection = PrepareSelectionTransfer();
        if (enabled)
        {
            _alternateSavedPrimaryCursor = preserveCursor;
            if (preserveCursor) { SaveCursor(); }
            _alternate = new Buffer(Columns, Rows);
        }
        else
        {
            _alternate = null;
            _alternateSavedPrimaryCursor = false;
            if (preserveCursor) { RestoreCursor(); }
        }
        if (selection is { } range && (Active.SelectionOwner != SelectionEpoch || ReadMarkedRange() is null))
        {
            ReprojectSelection(range.Move(HistoryCount, 0));
        }
        AlternateChanged?.Invoke(enabled);
    }

    internal void Tab(int count)
    {
        int column = Active.X;
        int direction = Math.Sign(count);
        int edge = direction < 0 ? 0 : Columns - 1;
        for (int remaining = Math.Abs(count); remaining > 0 && column != edge; remaining--)
        {
            do { column += direction; }
            while (column != edge && !_tabs.Contains(column));
        }
        SetColumn(column);
    }

    internal void MarkTab() => _tabs.Add(Active.X);
    internal void ClearTabs(bool all)
    {
        if (all) { _tabs.Clear(); }
        else { _ = _tabs.Remove(Active.X); }
    }

    private void SetDefaultTabs(int first, int last)
    {
        for (int column = Math.Max(8, (first + 7) / 8 * 8); column < last; column += 8) { _tabs.Add(column); }
    }

    internal void Reset()
    {
        bool wasAlternate = IsAlternate;
        var selection = PrepareSelectionTransfer();
        _primary = new Buffer(Columns, Rows);
        _primaryResizeAnchor = null;
        _primaryPresentationPadding = 0;
        _alternate = null;
        _alternateSavedPrimaryCursor = false;
        _history.Clear();
        _tabs.Clear();
        SetDefaultTabs(0, Columns);
        AutoWrap = true;
        Origin = Insert = false;
        Style = default;
        Link = null;
        if (selection is { } range) { ReprojectSelection(range); }
        if (wasAlternate) { AlternateChanged?.Invoke(false); }
    }

    private readonly record struct CursorState(int X, int Y, bool Wrap, CellStyle Style, bool Origin, bool AutoWrap);

    private sealed class Buffer(int columns, int rows)
    {
        internal int Columns { get; } = columns;
        internal TerminalRow[] Lines { get; } = Enumerable.Range(0, rows).Select(_ => new TerminalRow(columns)).ToArray();
        internal int X;
        internal int Y;
        internal int Top;
        internal int Bottom = rows - 1;
        internal bool PendingWrap;
        internal CursorState? Saved;
        internal long SelectionEpoch;
        internal long SelectionOwner;
        internal TerminalRow Row => Lines[Y];
    }
}
