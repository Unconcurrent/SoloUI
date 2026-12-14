using System.Buffers;

namespace SoloUI.Text;

internal static class HardLineBreak
{
    private static readonly SearchValues<char> _characters = SearchValues.Create("\r\n\v\f\u0085\u2028\u2029");

    internal static bool Contains(ReadOnlySpan<char> text) => text.ContainsAny(_characters);

    internal static int Count(ReadOnlySpan<char> text)
    {
        int count = 0;
        foreach (char character in text)
        {
            if (_characters.Contains(character)) { count++; }
        }
        return count;
    }

    internal static int Find(ReadOnlySpan<char> text, int start, out int length)
    {
        int relative = text[start..].IndexOfAny(_characters);
        if (relative < 0) { length = 0; return text.Length; }
        int index = start + relative;
        length = text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
        return index;
    }

    internal static void Flatten(Span<char> text)
    {
        int offset = 0;
        while ((offset = Find(text, offset, out int length)) < text.Length)
        {
            // A presentation can change the glyphs without changing the shared document offsets.
            text.Slice(offset, length).Fill(' ');
            offset += length;
        }
    }

    internal static int Normalize(ReadOnlySpan<char> text, Span<char> destination)
    {
        int start = 0;
        int written = 0;
        while (start < text.Length)
        {
            int end = Find(text, start, out int length);
            text[start..end].CopyTo(destination[written..]);
            written += end - start;
            if (length != 0) { destination[written++] = ' '; }
            start = end + length;
        }
        return written;
    }
}
