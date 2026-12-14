using System.Text;

namespace SoloUI.Platform.Wayland;

// Trims a borrowed, UTF-16 framework snapshot to the wire byte limit before it is copied.
internal readonly ref struct WaylandTextSnapshot(ReadOnlySpan<char> text, int caretByte, int anchorByte)
{
    internal const int MaxBytes = 4000;

    internal ReadOnlySpan<char> Text { get; } = text;
    internal int CaretByte { get; } = caretByte;
    internal int AnchorByte { get; } = anchorByte;
    internal bool HasSurrounding { get; } = true;

    internal static WaylandTextSnapshot Create(in TextInputState state, ReadOnlySpan<char> text)
    {
        if (!state.Enabled || state.Purpose == TextInputPurpose.Password)
        {
            return default;
        }

        ValidateOffsets(text, state);

        int start = Math.Min(state.Caret, state.SelectionAnchor);
        int end = Math.Max(state.Caret, state.SelectionAnchor);
        var selection = text.Slice(start, end - start);
        int bytes = Encoding.UTF8.GetByteCount(selection);
        if (bytes > MaxBytes || selection.Contains('\0'))
        {
            // Wayland requires the complete selection. Omitting surrounding
            // support is preferable to sending a false caret or partial range.
            return default;
        }

        bool left = true;
        bool right = true;
        while (left || right)
        {
            if (left)
            {
                int count = start > 0 && SplitsPair(text, start - 1) ? 2 : 1;
                if (start == 0 || text[start - 1] == '\0'
                    || bytes + Encoding.UTF8.GetByteCount(text.Slice(start - count, count)) > MaxBytes)
                {
                    left = false;
                }
                else
                {
                    start -= count;
                    bytes += Encoding.UTF8.GetByteCount(text.Slice(start, count));
                }
            }

            if (right)
            {
                int count = end < text.Length && SplitsPair(text, end + 1) ? 2 : 1;
                if (end == text.Length || text[end] == '\0'
                    || bytes + Encoding.UTF8.GetByteCount(text.Slice(end, count)) > MaxBytes)
                {
                    right = false;
                }
                else
                {
                    bytes += Encoding.UTF8.GetByteCount(text.Slice(end, count));
                    end += count;
                }
            }
        }

        return new(text.Slice(start, end - start),
            Encoding.UTF8.GetByteCount(text.Slice(start, state.Caret - start)),
            Encoding.UTF8.GetByteCount(text.Slice(start, state.SelectionAnchor - start)));
    }

    private static void ValidateOffsets(ReadOnlySpan<char> text, in TextInputState state)
    {
        if (state.Caret < 0 || state.Caret > text.Length || state.SelectionAnchor < 0 || state.SelectionAnchor > text.Length
            || SplitsPair(text, state.Caret) || SplitsPair(text, state.SelectionAnchor))
        {
            throw new ArgumentException("Text-input offsets must be UTF-16 scalar boundaries.", nameof(state));
        }
    }

    private static bool SplitsPair(ReadOnlySpan<char> text, int index) => index > 0 && index < text.Length
        && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);
}
