namespace SoloUI.Text;

internal sealed partial class TextEditState
{
    private string _text = string.Empty;
    private byte[] _graphemes = [];
    private byte[] _words = [];
    private bool _graphemesReady;
    private bool _wordsReady;

    internal string Text => _text;
    internal int Anchor { get; private set; }
    internal int Caret { get; private set; }
    internal TextAffinity AnchorAffinity { get; private set; }
    internal TextAffinity CaretAffinity { get; private set; }
    internal int SelectionStart => Math.Min(Anchor, Caret);
    internal int SelectionLength => Math.Abs(Caret - Anchor);
    internal bool HasSelection => Anchor != Caret;
    internal ReadOnlySpan<char> SelectedText => _text.AsSpan(SelectionStart, SelectionLength);

    internal bool SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.Equals(_text, text, StringComparison.Ordinal)) { return false; }
        _text = text;
        Anchor = Caret = 0;
        AnchorAffinity = CaretAffinity = TextAffinity.Forward;
        _graphemesReady = _wordsReady = false;
        return true;
    }

    internal bool Select(int anchor, int caret, TextAffinity anchorAffinity = TextAffinity.Forward,
        TextAffinity caretAffinity = TextAffinity.Forward)
    {
        ValidatePosition(anchor);
        ValidatePosition(caret);
        ValidateAffinity(anchorAffinity);
        ValidateAffinity(caretAffinity);
        int start = GraphemeStart(anchor);
        int end = GraphemeStart(caret);
        bool changed = start != Anchor || end != Caret || anchorAffinity != AnchorAffinity || caretAffinity != CaretAffinity;
        Anchor = start;
        Caret = end;
        AnchorAffinity = anchorAffinity;
        CaretAffinity = caretAffinity;
        return changed;
    }

    internal bool Extend(int index, TextAffinity affinity) => Select(Anchor, index, AnchorAffinity, affinity);
    internal bool Collapse(int index, TextAffinity affinity = TextAffinity.Forward) => Select(index, index, affinity, affinity);
    internal bool ClearSelection() => Collapse(Caret, CaretAffinity);
    internal bool SelectAll() => Select(0, _text.Length, TextAffinity.Forward, TextAffinity.Backward);

    internal bool SelectRange(int start, int length)
    {
        ValidatePosition(start);
        if (length < 0 || length > _text.Length - start) { throw new ArgumentOutOfRangeException(nameof(length)); }
        if (length == 0) { return Collapse(start); }
        return Select(GraphemeStart(start), GraphemeEnd(start + length), TextAffinity.Forward, TextAffinity.Backward);
    }

    internal bool MoveGrapheme(int direction, bool extend)
    {
        ValidateDirection(direction);
        TextAffinity affinity = direction < 0 ? TextAffinity.Backward : TextAffinity.Forward;
        if (!extend && HasSelection) { return Collapse(direction < 0 ? SelectionStart : SelectionStart + SelectionLength, affinity); }
        int index = direction < 0 ? PreviousGrapheme(Caret) : NextGrapheme(Caret);
        return extend ? Extend(index, affinity) : Collapse(index, affinity);
    }

    internal bool MoveWord(int direction, bool extend)
    {
        ValidateDirection(direction);
        TextAffinity affinity = direction < 0 ? TextAffinity.Backward : TextAffinity.Forward;
        if (!extend && HasSelection) { return Collapse(direction < 0 ? SelectionStart : SelectionStart + SelectionLength, affinity); }
        EnsureWords();
        int index = direction < 0 ? PreviousWord(Caret) : NextWord(Caret);
        return extend ? Extend(index, affinity) : Collapse(index, affinity);
    }

    internal bool SelectWord(int index, TextAffinity affinity)
    {
        var (start, length) = WordRange(index, affinity);
        return SelectRange(start, length);
    }

    internal (int Start, int Length) WordRange(int index, TextAffinity affinity)
    {
        ValidatePosition(index);
        ValidateAffinity(affinity);
        EnsureWords();
        int position = index == _text.Length || affinity == TextAffinity.Backward ? PreviousGrapheme(index) : GraphemeStart(index);
        int start = position;
        while (start > 0 && _words[start] == 0) { start--; }
        int end = position;
        if (end < _text.Length) { end++; }
        while (end < _text.Length && _words[end] == 0) { end++; }
        start = GraphemeStart(start);
        end = GraphemeEnd(end);
        return (start, end - start);
    }

    internal void Release()
    {
        _text = string.Empty;
        _graphemes = _words = [];
        _graphemesReady = _wordsReady = false;
        Anchor = Caret = 0;
        AnchorAffinity = CaretAffinity = TextAffinity.Forward;
    }

    private void ValidatePosition(int index)
    {
        if ((uint)index > (uint)_text.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
    }

    private static void ValidateDirection(int direction)
    {
        if (direction is not (-1 or 1)) { throw new ArgumentOutOfRangeException(nameof(direction)); }
    }

    private static void ValidateAffinity(TextAffinity affinity)
    {
        if (affinity is not (TextAffinity.Forward or TextAffinity.Backward))
        {
            throw new ArgumentOutOfRangeException(nameof(affinity));
        }
    }
}
