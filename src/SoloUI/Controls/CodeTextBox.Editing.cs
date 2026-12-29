using SoloUI.Input;

namespace SoloUI.Controls;

public sealed partial class CodeTextBox
{
    private const string _indent = "    ";
    private const string _pairs = "()[]{}\"\"''" + "\u0060\u0060";

    private bool CommitPair(ReadOnlySpan<char> input, TextInputDeliverySequence? delivery)
    {
        if (input.Length != 1 || ReadOnly || Editing.Selection is not { } selection || Editing.HasPreedit) return false;
        char c = input[0];
        int pair = _pairs.IndexOf(c, StringComparison.Ordinal);
        if (pair < 0) return false;
        int start = Math.Min(selection.Anchor, selection.Caret), length = Math.Abs(selection.Anchor - selection.Caret);
        string text = Text;
        if (start > 0 && text[start - 1] == '\\') return false;
        bool quote = c is '"' or '\'' or '\u0060';
        if (length == 0 && start < text.Length && text[start] == c && (quote || pair % 2 == 1))
            return Editing.SelectRange(start + 1, 0);
        if (pair % 2 == 1 || (length == 0 && ((start < text.Length && char.IsLetterOrDigit(text[start])) ||
            (quote && start > 0 && char.IsLetterOrDigit(text[start - 1]))))) return false;
        string replacement = c + text.Substring(start, length) + _pairs[pair + 1];
        return Editing.ReplaceRange(start, length, replacement, false, delivery, length + 1);
    }

    private bool HandleCodeKey(Key key, KeyModifiers modifiers)
    {
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        var chord = modifiers & ~KeyModifiers.Shift;
        bool primary = chord is KeyModifiers.Control or KeyModifiers.Meta;
        if (TryNavigate(key, chord, primary, shift)) return true;
        if (ReadOnly || Editing.Selection is not { } selected) return false;
        int start = Math.Min(selected.Anchor, selected.Caret), end = Math.Max(selected.Anchor, selected.Caret);
        string text = Text;
        var lines = Document.Lines;
        int first = lines.LineAt(start);
        int last = lines.LineAt(end > start ? end - 1 : start);
        int from = lines[first];
        int to = last + 1 == lines.Count ? text.Length : lines[last + 1];
        int contentEnd = last + 1 < lines.Count ? SeparatorStart(text, to) : to;
        if (chord == KeyModifiers.None && HandleInsertion(key, shift, text, start, end, from)) return true;
        if (primary && shift && key == Key.K) return DeleteLine(text, from, to);
        if (chord == KeyModifiers.Alt && key is Key.Up or Key.Down || primary && key == Key.D)
            return MoveLines(key, shift || primary, text, first, last, from, to, contentEnd);
        if (key == Key.Tab && chord == KeyModifiers.None) return Prefix(text, start, end, from, contentEnd, shift, false, "");
        string? marker = _language == null ? "//" : _language.LineComment;
        return primary && key == Key.Slash && !string.IsNullOrEmpty(marker) &&
            Prefix(text, start, end, from, contentEnd, shift, true, marker);
    }

    private bool TryNavigate(Key key, KeyModifiers chord, bool primary, bool shift)
    {
        if (primary && key is Key.F or Key.H) { ShowFind(key == Key.H); return true; }
        if (chord == KeyModifiers.None && key == Key.F3) { FindNext(shift); return true; }
        if (chord == KeyModifiers.None && key == Key.F8) { NavigateDiagnostic(shift); return true; }
        return false;
    }

    private static int SeparatorStart(string text, int nextLine) =>
        nextLine - (text.AsSpan(0, nextLine).EndsWith("\r\n", StringComparison.Ordinal) ? 2 : 1);

    private string LineEnding(string text, int from)
    {
        var lines = Document.Lines;
        int next = lines.LineAt(from) + 1;
        int boundary = next < lines.Count ? lines[next] : from;
        return boundary == 0 ? "\n" : text[SeparatorStart(text, boundary)..boundary];
    }

    private bool HandleInsertion(Key key, bool shift, string text, int start, int end, int from)
    {
        if (key is Key.Enter or Key.NumpadEnter)
        {
            var prefix = text.AsSpan(from, start - from);
            string indent = prefix[..(prefix.Length - prefix.TrimStart().Length)].ToString();
            bool open = start > 0 && text[start - 1] is '{' or '[' or '(';
            string ending = LineEnding(text, from);
            string insertion = ending + indent + (open ? _indent : "");
            int caret = insertion.Length;
            if (open && end < text.Length && text[end] == _pairs[_pairs.IndexOf(text[start - 1], StringComparison.Ordinal) + 1])
                insertion += ending + indent;
            return Editing.ReplaceRange(start, end - start, insertion, false, caretInInsertion: caret);
        }
        if (key == Key.Backspace && start == end && start > 0 && end < text.Length)
        {
            int pair = _pairs.IndexOf(text[start - 1], StringComparison.Ordinal);
            if (pair >= 0 && pair % 2 == 0 && _pairs[pair + 1] == text[end])
                return Editing.ReplaceRange(start - 1, 2, "", false);
        }
        if (key == Key.Tab && !shift && start == end)
            return Editing.ReplaceRange(start, 0, _indent.AsSpan((start - from) % _indent.Length), false);
        return false;
    }

    private bool DeleteLine(string text, int from, int to)
    {
        if (to == text.Length && from > 0 && (from == to || text[to - 1] != '\n'))
            from -= text[from - 1] == '\n' && from > 1 && text[from - 2] == '\r' ? 2 : 1;
        return Editing.ReplaceRange(from, to - from, "", false);
    }

    private bool MoveLines(Key key, bool duplicate, string text, int first, int last, int from, int to, int contentEnd)
    {
        var lines = Document.Lines;
        string block = text[from..contentEnd];
        if (duplicate)
        {
            var ending = LineEnding(text, lines[last]);
            Editing.ReplaceRange(contentEnd, 0, ending + block, false);
            Editing.SelectRange(key == Key.Up ? from : contentEnd + ending.Length, block.Length);
        }
        else if (key == Key.Up && first > 0)
        {
            int before = lines[first - 1];
            int boundary = SeparatorStart(text, from);
            Editing.ReplaceRange(before, contentEnd - before, block + text[boundary..from] + text[before..boundary], false);
            Editing.SelectRange(before, block.Length);
        }
        else if (key == Key.Down && last + 1 < lines.Count)
        {
            int stop = last + 2 < lines.Count ? SeparatorStart(text, lines[last + 2]) : text.Length;
            string next = text[to..stop] + text[contentEnd..to];
            Editing.ReplaceRange(from, stop - from, next + block, false);
            Editing.SelectRange(from + next.Length, block.Length);
        }
        return true;
    }

    private bool Prefix(string text, int start, int end, int from, int contentEnd, bool shift, bool comment, string marker)
    {
        var rows = text[from..contentEnd].Split('\n');
        bool remove = comment && rows.All(row => row.TrimStart().StartsWith(marker, StringComparison.Ordinal));
        for (int i = 0; i < rows.Length; i++)
        {
            string row = rows[i];
            int spaces = row.Length - row.TrimStart(' ', '\t').Length;
            if (comment)
            {
                rows[i] = remove ? row.Remove(spaces, marker.Length +
                    (row.AsSpan(spaces + marker.Length).StartsWith(' ') ? 1 : 0)) : row.Insert(spaces, marker + " ");
            }
            else rows[i] = !shift ? _indent + row : row.StartsWith('\t') ? row[1..] : row[Math.Min(spaces, _indent.Length)..];
        }
        string replacement = string.Join('\n', rows);
        Editing.ReplaceRange(from, contentEnd - from, replacement, false);
        if (start != end) Editing.SelectRange(from, replacement.Length);
        else Editing.SelectRange(Math.Max(from, start + replacement.Length - (contentEnd - from)), 0);
        return true;
    }
}
