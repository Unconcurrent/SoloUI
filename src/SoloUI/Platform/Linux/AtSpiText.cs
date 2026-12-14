namespace SoloUI.Platform.Linux;

internal static class AtSpiText
{
    internal static string Content(ControlDescription description) => description.State.HasFlag(ControlDescriptionState.Password)
        ? string.Empty : description.Value ?? (description.Role == ControlRole.Text ? description.Name : string.Empty);

    internal static int Length(string text)
    {
        int count = 0;
        foreach (var rune in text.EnumerateRunes()) { _ = rune; count++; }
        return count;
    }

    internal static string Slice(string text, int start, int end)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        int count = Length(text);
        if (end == -1) { end = count; }
        if (end < start || end > count) { throw new ArgumentOutOfRangeException(nameof(end)); }
        int index = 0;
        int first = 0;
        int last = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (index < start) { first += rune.Utf16SequenceLength; }
            if (index < end) { last += rune.Utf16SequenceLength; }
            index++;
        }
        return text[first..last];
    }

    internal static int Character(string text, int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        foreach (var rune in text.EnumerateRunes()) { if (offset-- == 0) { return rune.Value; } }
        return -1;
    }
}
