using System.Text;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const int _maxFileLinkLine = 4096;

    private LinkHit? HitOutputFile(ITerminalOutputFileLinkHandler handler, long row, int column)
    {
        if (!TryReadFileLine(row, column, out var firstRow, out var text, out int hit)) { return null; }
        var quoted = FindQuotedPath(text, hit);
        var (start, end) = quoted ?? FindFileToken(text, hit);
        if (start >= end) { return null; }
        string token = text[start..end];
        if (quoted.HasValue && end < text.Length)
        {
            int suffix = end + 1;
            if (suffix < text.Length && text[suffix] is ':' or '(')
            {
                int limit = suffix + 1;
                while (limit < text.Length && (char.IsAsciiDigit(text[limit]) || text[limit] is ':' or ',' or ')')) { limit++; }
                token += text[suffix..limit];
                end = limit;
            }
        }
        if (!LooksLikePath(token, quoted.HasValue)) { return null; }

        long startRow = firstRow;
        int startColumn = 0;
        int offset = 0;
        string? directory = null;
        for (long current = firstRow; offset < end; current++)
        {
            var cells = FileLinkRow(current, out _, out _);
            for (int index = 0; index < cells.Length; index++)
            {
                ref readonly var cell = ref cells[index];
                if (cell.Continuation) { continue; }
                int next = offset + (cell.Text?.Length ?? 1);
                if (next > start)
                {
                    if (cell.Link is not null || (cell.Style.Effects & CellEffects.Hidden) != 0) { return null; }
                    if (offset <= start)
                    {
                        startRow = current;
                        startColumn = index;
                        directory = cell.OutputDirectory;
                    }
                    // Partial rewrites can leave pieces of a relative token from different directories.
                    if (cell.OutputDirectory != directory) { directory = null; }
                    if (next >= end)
                    {
                        var file = handler.ResolveFile(token, directory);
                        if (file is not { Uri: { IsAbsoluteUri: true, IsFile: true, IsUnc: false } uri }) { return null; }
                        return new(startRow, current, startColumn, index + Math.Max(1, (int)cell.Width), uri, uri.AbsoluteUri, file);
                    }
                }
                offset = next;
            }
        }
        return null;
    }

    private bool TryReadFileLine(long row, int column, out long first, out string text, out int hit)
    {
        first = row;
        hit = -1;
        text = string.Empty;
        int previousCells = 0;
        var clicked = FileLinkRow(row, out _, out bool continued);
        if ((uint)column >= (uint)clicked.Length) { return false; }
        if (clicked[column].Continuation) { column--; }

        while (continued)
        {
            var previous = FileLinkRow(--first, out _, out continued);
            previousCells += Math.Max(1, previous.Length);
            if (previous.IsEmpty || previousCells >= _maxFileLinkLine) { return false; }
        }

        var line = new StringBuilder();
        for (long current = first; ; current++)
        {
            var cells = FileLinkRow(current, out bool wraps, out _);
            if (cells.IsEmpty) { return false; }
            for (int index = 0; index < cells.Length; index++)
            {
                ref readonly var cell = ref cells[index];
                if (current == row && index == column) { hit = line.Length; }
                if (cell.Continuation) { continue; }
                _ = line.Append(cell.Text ?? " ");
                if (line.Length > _maxFileLinkLine) { return false; }
            }
            if (!wraps) { break; }
        }
        if (hit < 0 || hit >= line.Length) { return false; }
        text = line.ToString();
        return true;
    }

    private ReadOnlySpan<TerminalCell> FileLinkRow(long row, out bool wraps, out bool continued)
    {
        wraps = continued = false;
        if (_heldGrid is { } held)
        {
            long index = row - held.FirstRow;
            if ((ulong)index >= (ulong)held.Rows.Length) { return default; }
            var entry = held.Rows[(int)index];
            wraps = entry.Wrapped;
            continued = entry.FromWrapped || entry.MissingWrapPrefix;
            return entry.Cells.AsSpan(0, entry.Used);
        }

        long timeline = row - TimelineBase;
        if ((ulong)timeline >= (ulong)_screen.TimelineLength) { return default; }
        var live = _screen.TimelineRow((int)timeline);
        wraps = live.Wrapped;
        continued = timeline == 0 ? live.Continued : ContinuesWrapped((int)timeline);
        return live.Cells.AsSpan(0, Math.Min(live.Used, _screen.Columns));
    }

    private static (int Start, int End)? FindQuotedPath(string text, int hit)
    {
        for (int index = 0; index <= hit; index++)
        {
            char quote = text[index];
            if (quote is not ('"' or '\'') ||
                index > 0 && !char.IsWhiteSpace(text[index - 1]) && text[index - 1] is not ('(' or '[' or ':')) { continue; }
            int end = text.IndexOf(quote, index + 1);
            if (end < 0) { return (0, 0); }
            if (hit <= end) { return (index + 1, end); }
            index = end;
        }
        return null;
    }

    private static (int Start, int End) FindFileToken(string text, int hit)
    {
        if (char.IsWhiteSpace(text[hit])) { return default; }
        int start = hit, end = hit + 1;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1])) { start--; }
        while (end < text.Length && !char.IsWhiteSpace(text[end])) { end++; }
        if (text[start] == '(')
        {
            while (end > start && text[end - 1] is '.' or ',' or ';' or ':') { end--; }
            return end > start + 2 && text[end - 1] == ')' && hit > start && hit < end - 1
                ? (start + 1, end - 1) : default;
        }
        if (text[start] is '[' or '{' or '<' || text[end - 1] is ']' or '}' or '>' or ',' or ';') { return default; }
        return (start, end);
    }
}
