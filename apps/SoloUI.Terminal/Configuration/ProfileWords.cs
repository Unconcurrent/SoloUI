using System.Text;

namespace SoloUI.Terminal.Configuration;

internal static class ProfileWords
{
    // Double quotes preserve Windows path separators. Quote either kind to preserve spaces and empty arguments.
    internal static List<string> Read(ReadOnlySpan<char> text)
    {
        var words = new List<string>();
        while (!(text = text.TrimStart()).IsEmpty)
        {
            int used = ReadWord(text, out string word);
            words.Add(word);
            text = text[used..];
        }
        return words;
    }

    private static int ReadWord(ReadOnlySpan<char> text, out string word)
    {
        var result = new StringBuilder();
        char quote = '\0';
        int index = 0;
        for (; index < text.Length; index++)
        {
            char current = text[index];
            if (current == '\0') { throw new FormatException("Shell words cannot contain a null character."); }
            if (quote == '\0' && char.IsWhiteSpace(current)) { break; }
            if (current == quote)
            {
                quote = '\0';
                continue;
            }
            if (quote == '\0' && current is '\'' or '"')
            {
                quote = current;
                continue;
            }
            if (current == '\\' && index + 1 < text.Length && Escapes(quote, text[index + 1]))
            {
                current = text[++index];
            }
            _ = result.Append(current);
        }
        if (quote != '\0') { throw new FormatException("Unterminated quoted value."); }
        word = result.ToString();
        return index;
    }

    private static bool Escapes(char quote, char next) => quote switch
    {
        '\'' => false,
        '"' => next is '"' or '\\',
        _ => char.IsWhiteSpace(next) || next is '\'' or '"',
    };
}
