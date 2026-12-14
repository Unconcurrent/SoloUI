using System.Text;

namespace SoloUI.Platform.X11;

internal static class X11ImeProtocol
{
    internal const uint PreeditCallbacks = 0x0002;
    internal const uint PreeditPosition = 0x0004;
    private const uint _statusNothing = 0x0400;
    private const uint _statusNone = 0x0800;

    internal static uint SelectStyle(ReadOnlySpan<uint> styles)
    {
        foreach (uint preedit in new[] { PreeditCallbacks, PreeditPosition })
        {
            uint none = preedit | _statusNone;
            if (styles.Contains(none)) { return none; }
            uint nothing = preedit | _statusNothing;
            if (styles.Contains(nothing)) { return nothing; }
        }
        return 0;
    }

    internal static bool TryReplacePreedit(string previous, uint offset, uint length, string replacement, uint caret,
        out string composition, out int cursor)
    {
        composition = previous;
        cursor = 0;
        if (!TryCharacterOffset(previous, offset, out int start) ||
            length > uint.MaxValue - offset ||
            !TryCharacterOffset(previous, offset + length, out int end))
        {
            return false;
        }

        string revised = string.Concat(previous.AsSpan(0, start), replacement, previous.AsSpan(end));
        if (!TryCharacterOffset(revised, caret, out cursor)) { return false; }
        composition = revised;
        return true;
    }

    internal static bool TryCharacterOffset(string text, uint characters, out int offset)
    {
        offset = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (characters == 0) { return true; }
            characters--;
            offset += rune.Utf16SequenceLength;
        }
        return characters == 0;
    }
}
