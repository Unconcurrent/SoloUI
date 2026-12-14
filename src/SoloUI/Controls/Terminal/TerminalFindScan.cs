using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SoloUI.Controls.Terminal;

internal readonly record struct TerminalFindOptions(bool CaseSensitive, bool WholeWord, bool Regex);

internal readonly record struct TerminalMatch(TerminalPoint First, TerminalPoint Last);

internal sealed class TerminalFindScan(TerminalScreen screen, string query, TerminalFindOptions options, bool overlap = false)
{
    private const int _limit = 20_000;
    private readonly Regex? _regex = options.Regex && query.Length != 0 ? new Regex(query,
        RegexOptions.CultureInvariant | (options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase),
        TimeSpan.FromMilliseconds(40)) : null;
    private readonly ArrayBufferWriter<char> _line = new();
    private readonly List<int> _ends = [];
    private readonly List<ResultLine> _results = [];
    private int _row;
    private int _start;
    private int _textStart;
    private Reuse? _reuse;

    internal List<TerminalMatch> Matches { get; } = [];
    internal int Count { get; private set; }
    internal bool Limited => Count > Matches.Count;
    internal int RowsRead => _row;
    internal int FirstSearchedRow { get; private set; }

    private readonly record struct ResultLine(int Start, int End, int FirstIndex, int Count);

    private sealed record Reuse(TerminalFindScan Source, int Evicted, int End, int Head);

    internal TerminalFindScan ContinueAfterOutput(int evicted, int oldHistory)
    {
        var next = new TerminalFindScan(screen, query, options, overlap);
        int end = Math.Clamp(Math.Min(_reuse?.End ?? _start, oldHistory) - evicted, 0, screen.HistoryCount);
        while (end > 0 && screen.TimelineRow(end - 1).Wrapped) { end--; }
        if (end == 0) { return next; }

        // Eviction can change the word and anchor context of the new first logical line.
        int shifted = evicted + (_reuse?.Evicted ?? 0);
        int head = 0;
        if (shifted > 0)
        {
            head = 1;
            while (head < end && screen.TimelineRow(head - 1).Wrapped) { head++; }
        }
        next._reuse = new(_reuse?.Source ?? this, shifted, end, head);

        // An unfinished repair already decoded immutable history. Drop only its now-evicted prefix.
        if (_reuse is { } prior && evicted < _row && head == prior.Head - evicted)
        {
            int skip = evicted == 0 ? 0 : _ends[evicted - 1];
            next._line.Write(_line.WrittenSpan[skip..]);
            for (int i = evicted; i < _ends.Count; i++) { next._ends.Add(_ends[i] - skip); }
            next._row = _row - evicted;
        }
        next.ReuseWhenReady();
        return next;
    }

    private void ReuseWhenReady()
    {
        if (_reuse is not { } reuse || _row < reuse.Head) { return; }
        _reuse = null;
        int first = reuse.Source.FirstLineEndingAtOrAfter(reuse.Head + reuse.Evicted);
        for (int i = first; i < reuse.Source._results.Count; i++)
        {
            var line = reuse.Source._results[i];
            if (line.End >= reuse.End + reuse.Evicted) { break; }
            if (line.Start < reuse.Head + reuse.Evicted) { continue; }
            if (!Limited)
            {
                int last = Math.Min(reuse.Source.Matches.Count, line.FirstIndex + line.Count);
                for (int index = line.FirstIndex; index < last && Matches.Count < _limit; index++)
                {
                    var match = reuse.Source.Matches[index];
                    Matches.Add(new(match.First with { Row = match.First.Row - reuse.Evicted },
                        match.Last with { Row = match.Last.Row - reuse.Evicted }));
                }
            }
            _results.Add(new(line.Start - reuse.Evicted, line.End - reuse.Evicted, Count, line.Count));
            Count += line.Count;
        }
        _row = _start = reuse.End;
    }

    internal TerminalFindScan? ReadRetainedBody()
    {
        if (_reuse is not { } reuse) { return null; }
        // The cut head is still being checked. The rest of history and a reread of the live tail can already be used.
        var body = new TerminalFindScan(screen, query, options, overlap)
        {
            _row = reuse.Head,
            _reuse = reuse,
            FirstSearchedRow = reuse.Head,
        };
        body.ReuseWhenReady();
        return body;
    }

    internal bool Step(int rowBudget)
    {
        if (query.Length == 0) { return true; }
        long started = Stopwatch.GetTimestamp();
        while (_row < screen.TimelineLength && rowBudget-- > 0)
        {
            if (_ends.Count == 0) { _textStart = _start; }
            var row = screen.TimelineRow(_row++);
            Append(row);
            if (!row.Wrapped || _row == screen.TimelineLength)
            {
                _ = MatchLine(-1, -1, out int found);
                if (found > 0) { _results.Add(new(_start, _row - 1, Count, found)); }
                Count += found;
                ClearLine();
                _start = _row;
                ReuseWhenReady();
            }
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 5) { break; }
        }
        return _row == screen.TimelineLength;
    }

    internal TerminalMatch MatchAt(int index)
    {
        if ((uint)index < (uint)Matches.Count) { return Matches[index]; }
        int low = 0, high = _results.Count;
        while (low < high)
        {
            int mid = low + ((high - low) >> 1);
            if (_results[mid].FirstIndex <= index) { low = mid + 1; }
            else { high = mid; }
        }
        var line = _results[low - 1];
        ReadLine(line);
        return MatchLine(index - line.FirstIndex, -1, out _) ?? throw new InvalidOperationException("A search result moved.");
    }

    internal int IndexAtOrAfter(TerminalPoint point)
    {
        int cached = LowerBound(point);
        if (cached < Matches.Count || !Limited) { return cached; }
        int low = FirstLineEndingAtOrAfter(point.Row);
        if (low == _results.Count) { return Count; }
        var line = _results[low];
        if (point.Row < line.Start) { return Math.Max(cached, line.FirstIndex); }
        ReadLine(line);
        int offset = point.Row > line.Start ? _ends[point.Row - line.Start - 1] : 0;
        var row = screen.TimelineRow(point.Row);
        foreach (var cell in row.Cells.AsSpan(0, Math.Min(point.Column, row.Used)))
        {
            if (!cell.Continuation) { offset += cell.Text?.Length ?? 1; }
        }
        _ = MatchLine(-1, offset, out int preceding);
        return Math.Max(cached, line.FirstIndex + preceding);
    }

    private int FirstLineEndingAtOrAfter(int row)
    {
        int low = 0, high = _results.Count;
        while (low < high)
        {
            int mid = low + ((high - low) >> 1);
            if (_results[mid].End < row) { low = mid + 1; }
            else { high = mid; }
        }
        return low;
    }

    private void ReadLine(ResultLine line)
    {
        ClearLine();
        _textStart = line.Start;
        for (int row = line.Start; row <= line.End; row++) { Append(screen.TimelineRow(row)); }
    }

    private void Append(TerminalRow row)
    {
        foreach (var cell in row.Cells.AsSpan(0, row.Used))
        {
            if (!cell.Continuation) { _line.Write((cell.Text ?? " ").AsSpan()); }
        }
        _ends.Add(_line.WrittenCount);
    }

    private void ClearLine()
    {
        _line.ResetWrittenCount();
        _ends.Clear();
    }

    internal int LowerBound(TerminalPoint point, bool useEnd = false)
    {
        int first = 0, end = Matches.Count;
        while (first < end)
        {
            int mid = first + ((end - first) >> 1);
            TerminalPoint boundary = useEnd ? Matches[mid].Last : Matches[mid].First;
            if (Compare(boundary, point) < 0) { first = mid + 1; }
            else { end = mid; }
        }
        return first;
    }

    internal static int Compare(TerminalPoint a, TerminalPoint b) => a.Row == b.Row ? a.Column.CompareTo(b.Column) : a.Row.CompareTo(b.Row);

    private TerminalMatch? MatchLine(int ordinal, int offset, out int count)
    {
        var line = _line.WrittenSpan;
        int accepted = 0;
        TerminalMatch? found = null;
        if (_regex is { } regex)
        {
            foreach (var match in regex.EnumerateMatches(line))
            {
                if (match.Length != 0 && IsWholeMatch(line, match.Index, match.Length) && Record(match.Index, match.Length)) { break; }
            }
        }
        else
        {
            var comparison = options.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int cursor = 0;
            while (cursor < line.Length)
            {
                int relative = line[cursor..].IndexOf(query, comparison);
                if (relative < 0) { break; }
                int index = cursor + relative;
                bool whole = IsWholeMatch(line, index, query.Length);
                if (whole && Record(index, query.Length)) { break; }
                cursor = index + (whole && !overlap ? query.Length : 1);
            }
        }
        count = accepted;
        return found;

        bool Record(int index, int length)
        {
            if (ordinal == accepted || offset >= 0 && index >= offset)
            {
                found = new(CellAt(index), CellAt(index + length - 1));
                return true;
            }
            if (ordinal < 0 && offset < 0 && Matches.Count < _limit && Count + accepted == Matches.Count)
            {
                Matches.Add(new(CellAt(index), CellAt(index + length - 1)));
            }
            accepted++;
            return false;
        }
    }

    private bool IsWholeMatch(ReadOnlySpan<char> line, int index, int length) => !options.WholeWord ||
        !IsWordBefore(line[..index]) && !IsWordAfter(line[(index + length)..]);

    private static bool IsWordBefore(ReadOnlySpan<char> text) =>
        Rune.DecodeLastFromUtf16(text, out var rune, out _) == OperationStatus.Done && IsWord(rune);

    private static bool IsWordAfter(ReadOnlySpan<char> text) =>
        Rune.DecodeFromUtf16(text, out var rune, out _) == OperationStatus.Done && IsWord(rune);

    private static bool IsWord(Rune rune) => Rune.IsLetterOrDigit(rune) || Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private TerminalPoint CellAt(int offset)
    {
        int row = _ends.BinarySearch(offset + 1);
        if (row < 0) { row = ~row; }
        while (row > 0 && _ends[row - 1] > offset) { row--; }
        if (row > 0) { offset -= _ends[row - 1]; }
        var source = screen.TimelineRow(_textStart + row);
        for (int column = 0; column < source.Used; column++)
        {
            var cell = source.Cells[column];
            if (cell.Continuation) { continue; }
            offset -= cell.Text?.Length ?? 1;
            if (offset < 0) { return new(_textStart + row, column); }
        }
        throw new InvalidOperationException("A terminal search offset did not map to a cell.");
    }
}
