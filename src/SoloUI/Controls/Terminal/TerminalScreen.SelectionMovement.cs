using System.Buffers;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalScreen
{
    private const int _redrawProbeRows = 8;
    private readonly Dictionary<TerminalRow, RowBeforeRewrite> _rowsBeforeRewrite = [];
    private readonly HashSet<(int Row, int Column)> _redrawCandidates = [];
    private long _selectionRedrawVersion = 1;
    private bool _canCaptureSelectionFrame;
    private bool _redrawDirty;
    private SelectionFrame? _selectionBeforeRewrite;

    private sealed record SelectionFrame(TerminalRow Source, int Row, SelectionEvidence[] Rows, long LiveStart);
    private readonly record struct SelectionEvidence(TerminalRow Source, int Row, SelectionClue[] Clues);
    private readonly record struct SelectionClue(int Column, string Text);
    private readonly record struct RowBeforeRewrite(string?[] Text, int Used);

    private void RememberRowBeforeRewrite(TerminalRow row)
    {
        if (SelectionEpoch == 0) { return; }
        _redrawDirty = true;
        if (row.SelectionRedrawVersion == _selectionRedrawVersion) { return; }
        // Keep a row's original contents until the selection settles or that row leaves the live grid.
        // Output may publish a destination long before it changes the original selected cells.
        row.SelectionRedrawVersion = _selectionRedrawVersion;
        string?[] text = row.Used == 0 ? [] : ArrayPool<string?>.Shared.Rent(row.Used);
        for (int column = 0; column < row.Used; column++) { text[column] = row.Cells[column].Text; }
        _rowsBeforeRewrite.Add(row, new(text, row.Used));
    }

    private void ReleaseRedrawRows()
    {
        _redrawDirty = false;
        _selectionBeforeRewrite = null;
        if (_rowsBeforeRewrite.Count == 0) { return; }
        foreach (var row in _rowsBeforeRewrite.Values)
        {
            if (row.Used != 0) { ArrayPool<string?>.Shared.Return(row.Text, clearArray: true); }
        }
        _rowsBeforeRewrite.Clear();
        _selectionRedrawVersion++;
    }

    private void ForgetRowBeforeRewrite(TerminalRow row)
    {
        if (row.SelectionRedrawVersion != _selectionRedrawVersion) { return; }
        _redrawDirty = true;
        row.SelectionRedrawVersion = 0;
        if (_rowsBeforeRewrite.Remove(row, out var snapshot) && snapshot.Used != 0)
        {
            ArrayPool<string?>.Shared.Return(snapshot.Text, clearArray: true);
        }
    }

    private void BeforeSelectionRewrite(TerminalRow row, int first, int end)
    {
        if ((_selectionFrame is not null && !_canCaptureSelectionFrame) || !HasSelectionMarks(row)) { return; }
        while (first < end && !row.Cells[first].Selected) { first++; }
        if (first == end) { return; }
        int index = Array.IndexOf(Active.Lines, row);
        if (index < 0) { return; }

        // Take evenly spaced evidence from the selected rows before the redraw changes them.
        // Neighboring selected rows can establish movement even if the first one is completely replaced.
        var lines = Active.Lines;
        int count = 0;
        foreach (var line in lines) { if (HasSelectionMarks(line)) { count++; } }
        int step = Math.Max(1, (count + _redrawProbeRows - 1) / _redrawProbeRows);
        var evidence = new List<SelectionEvidence>(_redrawProbeRows);
        int position = 0;
        for (int line = 0; line < lines.Length; line++)
        {
            var source = lines[line];
            if (!HasSelectionMarks(source) || position++ % step != 0) { continue; }
            if (SampleSelectionClues(source) is { Length: > 0 } clues) { evidence.Add(new(source, line, clues)); }
        }
        if (evidence.Count != 0)
        {
            _selectionFrame = new(row, index, evidence.ToArray(), LinesScrolled);
            _selectionBeforeRewrite ??= _selectionFrame;
            _canCaptureSelectionFrame = false;
        }
    }

    private static SelectionClue[] SampleSelectionClues(TerminalRow row)
    {
        var cells = row.Cells;
        int first = 0, last = row.Used - 1;
        while (first <= last && !cells[first].Selected) { first++; }
        if (first > last) { return []; }
        while (!cells[last].Selected) { last--; }
        int start = Math.Max(0, first - 6);
        int stop = Math.Min(row.Used, last + 7);
        int stride = Math.Max(1, (stop - start + 15) / 16);
        var clues = new List<SelectionClue>(16);
        for (int block = start; block < stop; block += stride)
        {
            int endOfBlock = Math.Min(stop, block + stride);
            for (int column = block; column < endOfBlock; column++)
            {
                if (cells[column].Text is not { Length: > 0 } text || string.IsNullOrWhiteSpace(text)) { continue; }
                clues.Add(new(column, text));
                break;
            }
        }
        return clues.ToArray();
    }

    private void RememberDiscardedSelection(TerminalRow row)
    {
        if (_lostSelection is not null || !HasSelectionMarks(row)) { return; }
        _lostSelection = ReadMarkedRange() ?? _selectionRange;
    }

    private void RememberDiscardedSelection(TerminalRow row, int first, int end)
    {
        if (_lostSelection is not null || !HasSelectionMarks(row)) { return; }
        foreach (var cell in row.Cells.AsSpan(first, end - first))
        {
            if (!cell.Selected) { continue; }
            RememberDiscardedSelection(row);
            break;
        }
    }

    private SelectionRange? ReadMarkedRange()
    {
        SelectionRange? range = null;
        for (int index = 0; index < TimelineLength; index++)
        {
            var row = TimelineRow(index);
            if (!HasSelectionMarks(row)) { continue; }
            var cells = row.Cells;
            int first = 0, last = cells.Length - 1;
            while (first <= last && !cells[first].Selected) { first++; }
            if (first > last) { continue; }
            while (!cells[last].Selected) { last--; }
            range = range is { } found ? found with { LastRow = index, LastColumn = last } : new(index, first, index, last);
        }
        return range;
    }

    internal void PublishSelection()
    {
        if (!_redrawDirty && _lostSelection is null) { return; }
        _canCaptureSelectionFrame = true;
        ReconcileSelection();
        _redrawDirty = false;
    }

    private void ReconcileSelection()
    {
        if (SelectionEpoch == 0) { return; }
        var lost = _lostSelection;
        _lostSelection = null;
        var latest = _selectionFrame;
        var before = _selectionBeforeRewrite;
        if (latest is not null && TryFollowRedraw(latest, lost, updateCapture: true)) { return; }
        // A source-first overwrite can publish one edited cell at a time before a destination exists.
        // Compare against the first source as well as the latest, so those edits cannot erase the clues.
        if (before is not null && !ReferenceEquals(before, latest) && TryFollowRedraw(before, lost, updateCapture: false)) { return; }

        if ((latest ?? before) is { } frame)
        {
            bool retained = HasSelectionMarks(frame.Source);
            int current = retained ? Array.IndexOf(Active.Lines, frame.Source) : -1;
            if (current < 0 && retained && !HasSelectedText(frame.Source) && ReadMarkedRange() is { } previousRange &&
                LiveRangeBeforeRedraw(frame, previousRange) is { } live)
            {
                ReprojectSelection(live);
                return;
            }
            if (current < 0) { _selectionFrame = null; }
        }
        if (lost is { } previous && ReadMarkedRange() is null) { ReprojectSelection(previous); }
    }

    private bool TryFollowRedraw(SelectionFrame frame, SelectionRange? lost, bool updateCapture)
    {
        if (FindRedrawShift(frame, updateCapture) is not { } shift) { return false; }
        bool retained = HasSelectionMarks(frame.Source);
        int current = retained ? Array.IndexOf(Active.Lines, frame.Source) : -1;
        var range = ReadMarkedRange() ?? lost ?? _selectionRange;
        if (range.FirstRow >= HistoryCount)
        {
            int row = current < 0 ? frame.Row : current;
            ReprojectLiveSelection(range.Move(frame.Row + shift.Row - row, shift.Column));
            return true;
        }
        if (current >= 0 || !retained || LiveRangeBeforeRedraw(frame, range) is not { } live) { return false; }
        // A redraw can erase its old grid before pushing the blank rows into history.
        ReprojectLiveSelection(live.Move(shift.Row, shift.Column));
        return true;
    }

    private void ReprojectLiveSelection(SelectionRange range) => ReprojectSelection(range with
    {
        FirstRow = Math.Max(HistoryCount, range.FirstRow),
        LastRow = Math.Max(HistoryCount, range.LastRow),
    });

    private SelectionRange? LiveRangeBeforeRedraw(SelectionFrame frame, SelectionRange range)
    {
        long formerLiveStart = frame.LiveStart - (LinesScrolled - HistoryCount);
        if (range.FirstRow < formerLiveStart) { return null; }
        int first = (int)Math.Clamp(range.FirstRow - formerLiveStart, 0, Rows - 1);
        int last = (int)Math.Clamp(range.LastRow - formerLiveStart, first, Rows - 1);
        return range with { FirstRow = HistoryCount + first, LastRow = HistoryCount + last };
    }

    private static bool HasSelectedText(TerminalRow row)
    {
        foreach (var cell in row.Cells.AsSpan(0, row.Used))
        {
            if (cell.Selected && cell.Text is { Length: > 0 }) { return true; }
        }
        return false;
    }

    private (int Row, int Column)? FindRedrawShift(SelectionFrame frame, bool updateCapture)
    {
        if (_rowsBeforeRewrite.Count == 0) { return null; }
        int baseline = 0, total = 0, mostClues = 0;
        foreach (var evidence in frame.Rows)
        {
            total += evidence.Clues.Length;
            mostClues = Math.Max(mostClues, evidence.Clues.Length);
            if (HasSelectionMarks(evidence.Source)) { baseline += MatchClues(evidence.Source, evidence.Clues, 0); }
        }
        int changed = total - baseline;
        if (changed == 0)
        {
            if (updateCapture) { _selectionFrame = null; }
            return null;
        }
        foreach (var evidence in frame.Rows) { CollectRedrawCandidates(evidence); }
        bool hasDestination = _redrawCandidates.Count != 0;
        if (updateCapture) { _canCaptureSelectionFrame = !hasDestination; }
        if (changed <= Math.Max(1, total / 4) && baseline != 0)
        {
            // Keep highlighting the mostly intact source. More of its rewrite can still arrive later,
            // so keep the original clues while there is a changed destination that could explain it.
            if (updateCapture && !hasDestination) { _selectionFrame = null; }
            _redrawCandidates.Clear();
            return null;
        }
        int best = Math.Max(baseline + 1, RequiredMatches(mostClues)) - 1;
        (int Row, int Column)? found = null;
        foreach (var shift in _redrawCandidates)
        {
            int score = ScoreRedrawShift(frame, shift);
            if (score < best) { continue; }
            found = score > best ? shift : null;
            best = score;
        }
        _redrawCandidates.Clear();
        return found;
    }

    private void CollectRedrawCandidates(SelectionEvidence evidence)
    {
        var clues = evidence.Clues;
        for (int index = 0; index < Rows; index++)
        {
            var row = Active.Lines[index];
            if (!_rowsBeforeRewrite.TryGetValue(row, out var before)) { continue; }
            for (int shift = -clues[^1].Column; shift < row.Used - clues[0].Column; shift++)
            {
                if (index == evidence.Row && shift == 0 || !HasNewMatch(row, before, clues, shift)) { continue; }
                _ = _redrawCandidates.Add((index - evidence.Row, shift));
            }
        }
    }

    private static bool HasNewMatch(TerminalRow row, RowBeforeRewrite before, SelectionClue[] clues, int shift)
    {
        int required = RequiredMatches(clues.Length);
        int matches = 0;
        bool gainedMatch = false;
        foreach (var clue in clues)
        {
            int column = clue.Column + shift;
            if ((uint)column >= (uint)row.Used || row.Cells[column].Text != clue.Text) { continue; }
            matches++;
            gainedMatch |= column >= before.Used || before.Text[column] != clue.Text;
            if (matches >= required && gainedMatch) { return true; }
        }
        return false;
    }

    private static int RequiredMatches(int clues) => Math.Min(clues, Math.Max(3, (clues + 1) / 2));

    private int ScoreRedrawShift(SelectionFrame frame, (int Row, int Column) shift)
    {
        int score = 0;
        foreach (var evidence in frame.Rows)
        {
            int row = evidence.Row + shift.Row;
            if ((uint)row < (uint)Rows) { score += MatchClues(Active.Lines[row], evidence.Clues, shift.Column); }
        }
        return score;
    }

    private static int MatchClues(TerminalRow row, SelectionClue[] clues, int shift)
    {
        int score = 0;
        foreach (var clue in clues)
        {
            int column = clue.Column + shift;
            if ((uint)column < (uint)row.Used && row.Cells[column].Text == clue.Text) { score++; }
        }
        return score;
    }

    private void ReprojectSelection(SelectionRange range)
    {
        _selectionFrame = null;
        ReleaseRedrawRows();
        range = range.Clip(TimelineLength, Columns);
        int firstColumn = Math.Min(range.FirstColumn, Columns - 1);
        int lastColumn = Math.Max(range.LastColumn, 0);
        if (range.FirstRow == range.LastRow) { lastColumn = Math.Max(firstColumn, lastColumn); }
        var first = new TerminalPoint(range.FirstRow, firstColumn);
        var last = new TerminalPoint(range.LastRow, lastColumn);
        ProjectSelection(new(first.Row, first.Column, last.Row, last.Column),
            _selectionReversed ? last : first, _selectionReversed ? first : last, keepBlankCells: true);
    }

    private SelectionRange? PrepareSelectionTransfer()
    {
        if (SelectionEpoch == 0) { return null; }
        var range = ReadMarkedRange() ?? _lostSelection ?? _selectionRange;
        int first = Math.Clamp(range.FirstRow - HistoryCount, 0, Rows - 1);
        int last = Math.Clamp(range.LastRow - HistoryCount, first, Rows - 1);
        _selectionFrame = null;
        _lostSelection = null;
        ReleaseRedrawRows();
        return range with { FirstRow = first, LastRow = last };
    }
}
