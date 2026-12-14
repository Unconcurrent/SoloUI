using OneFont;

namespace SoloUI.Text;

internal sealed partial class TextEditState
{
    internal int PreviousGrapheme(int index)
    {
        ValidatePosition(index);
        EnsureGraphemes();
        if (index > 0) { index--; }
        while (index > 0 && _graphemes[index] == 0) { index--; }
        return index;
    }

    internal int NextGrapheme(int index)
    {
        ValidatePosition(index);
        EnsureGraphemes();
        if (index < _text.Length) { index++; }
        while (index < _text.Length && _graphemes[index] == 0) { index++; }
        return index;
    }

    private int GraphemeStart(int index)
    {
        EnsureGraphemes();
        while (index > 0 && _graphemes[index] == 0) { index--; }
        return index;
    }

    private int GraphemeEnd(int index)
    {
        EnsureGraphemes();
        while (index < _text.Length && _graphemes[index] == 0) { index++; }
        return index;
    }

    private int PreviousWord(int index)
    {
        int end = index;
        if (index > 0) { index--; }
        while (index > 0 && _words[index] == 0) { index--; }
        while (index > 0 && IsWhitespace(index, end))
        {
            end = index--;
            while (index > 0 && _words[index] == 0) { index--; }
        }

        return GraphemeStart(index);
    }

    private int NextWord(int index)
    {
        if (index < _text.Length) { index++; }
        while (index < _text.Length && _words[index] == 0) { index++; }
        while (index < _text.Length && char.IsWhiteSpace(_text[index]))
        {
            index++;
            while (index < _text.Length && _words[index] == 0) { index++; }
        }

        return GraphemeEnd(index);
    }

    private bool IsWhitespace(int start, int end)
    {
        for (int index = start; index < end; index++) { if (!char.IsWhiteSpace(_text[index])) { return false; } }
        return true;
    }

    private void EnsureGraphemes()
    {
        if (_graphemesReady) { return; }
        Ensure(ref _graphemes, _text.Length + 1);
        TextSegmentation.FillGraphemeStarts(_text, _graphemes);
        _graphemesReady = true;
    }

    private void EnsureWords()
    {
        if (_wordsReady) { return; }
        Ensure(ref _words, _text.Length + 1);
        TextSegmentation.FillWordStarts(_text, _words);
        _wordsReady = true;
    }

    private static void Ensure(ref byte[] storage, int count)
    {
        if (storage.Length >= count) { return; }
        Array.Resize(ref storage, Math.Max(count, Math.Max(64, storage.Length * 2)));
    }
}
