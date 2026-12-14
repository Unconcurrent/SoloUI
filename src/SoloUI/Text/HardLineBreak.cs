using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Text;

internal static class HardLineBreak
{
    private static readonly SearchValues<char> _characters = SearchValues.Create("\r\n\v\f\u0085\u2028\u2029");

    internal static bool Contains(ReadOnlySpan<char> text) => IndexOf(text) >= 0;

    private readonly record struct Characters(ushort A, ushort B, ushort C, ushort D, ushort E, ushort F, ushort G, ushort H);

    private readonly record struct Block(Characters First, Characters Second);

    // The first character outside this range needs an exact check. A mixed-script suffix still
    // uses the vectorized Unicode search, so non-ASCII input never degenerates into a scalar scan.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NeedsCheck(ushort c) => (ushort)(c - 14) > 127 - 14;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NeedsCheck(Characters group) =>
        NeedsCheck(group.A) | NeedsCheck(group.B) | NeedsCheck(group.C) | NeedsCheck(group.D) |
        NeedsCheck(group.E) | NeedsCheck(group.F) | NeedsCheck(group.G) | NeedsCheck(group.H);

    private static int IndexOf(ReadOnlySpan<char> text)
    {
        if (!OperatingSystem.IsBrowser()) { return text.IndexOfAny(_characters); }
        var blocks = MemoryMarshal.Cast<char, Block>(text);
        int i = 0;
        foreach (var block in blocks)
        {
            if (NeedsCheck(block.First) | NeedsCheck(block.Second)) { break; }
            i += 16;
        }
        for (; i <= text.Length - 8; i += 8)
        {
            var group = MemoryMarshal.Read<Characters>(MemoryMarshal.AsBytes(text[i..]));
            if ((Match(group.A) | Match(group.B) | Match(group.C) | Match(group.D) |
                Match(group.E) | Match(group.F) | Match(group.G) | Match(group.H)) != 0) { break; }
        }
        for (; i < text.Length; i++)
        {
            if (Match(text[i]) != 0) { return i; }
        }
        return -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Match(ushort c) =>
        ((uint)(c - '\n') <= 3 ? 1 : 0) | (c == 0x85 ? 1 : 0) | ((c >> 1) == 0x1014 ? 1 : 0);

    internal static int Find(ReadOnlySpan<char> text, int start, out int length)
    {
        int relative = IndexOf(text[start..]);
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
