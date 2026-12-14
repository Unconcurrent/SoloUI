using System.Drawing;

namespace SoloUI.Text;

/// <summary>Applies a font, colour, or both to a range of a text source.</summary>
/// <remarks>The style at the beginning of a grapheme applies to the whole grapheme.</remarks>
public readonly record struct TextStyleRange
{
    /// <summary>Creates a style range; offsets and lengths count UTF-16 code units.</summary>
    public TextStyleRange(int start, int length, Font? font = null, Color color = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, int.MaxValue - start);
        Start = start;
        Length = length;
        Font = font;
        Color = color;
    }

    /// <summary>Gets the first code unit of the range.</summary>
    public int Start { get; }

    /// <summary>Gets the number of code units in the range.</summary>
    public int Length { get; }

    /// <summary>Gets the font request, or null to use the presentation font.</summary>
    public Font? Font { get; }

    /// <summary>Gets the explicit colour, or Empty to use the presentation foreground.</summary>
    public Color Color { get; }
}

internal sealed class TextStyles
{
    private TextStyleRange[] _ranges;
    private int _count;

    internal TextStyles(IEnumerable<TextStyleRange> ranges, int length)
    {
        _ranges = ranges.ToArray();
        Array.Sort(_ranges, static (left, right) => left.Start.CompareTo(right.Start));
        int end = 0;
        foreach (TextStyleRange range in _ranges)
        {
            if (range.Length == 0) { continue; }
            int next = range.Start + range.Length;
            if (range.Start < end || next > length)
            {
                throw new ArgumentException("Text styles must be nonoverlapping ranges in the source.", nameof(ranges));
            }
            end = next;
            _ranges[_count++] = range;
            UsesFonts |= range.Font is not null;
        }
        Array.Clear(_ranges, _count, _ranges.Length - _count);
    }

    internal object Identity { get; } = new();
    internal bool UsesFonts { get; private set; }

    internal TextStyleRange At(int offset)
    {
        int low = 0;
        int high = _count - 1;
        while (low <= high)
        {
            int index = low + ((high - low) / 2);
            TextStyleRange range = _ranges[index];
            if (offset < range.Start) { high = index - 1; }
            else if (offset - range.Start >= range.Length) { low = index + 1; }
            else { return range; }
        }
        return default;
    }

    internal void Apply(TextChange change)
    {
        if (change.Rotation is { } rotation)
        {
            ApplyRotation(rotation, change.Source.Length);
            return;
        }

        int written = 0;
        UsesFonts = false;
        int removedEnd = change.Start + change.Removed;
        for (int index = 0; index < _count; index++)
        {
            TextStyleRange range = _ranges[index];
            int start = range.Start;
            int end = start + range.Length;
            if (start >= removedEnd) { start += change.Inserted - change.Removed; }
            else if (start > change.Start) { start = change.Start + change.Inserted; }
            if (end > removedEnd) { end += change.Inserted - change.Removed; }
            else if (end > change.Start) { end = change.Start; }
            if (end <= start) { continue; }
            _ranges[written++] = new(start, end - start, range.Font, range.Color);
            UsesFonts |= range.Font is not null;
        }
        Array.Clear(_ranges, written, _count - written);
        _count = written;
    }

    private void ApplyRotation(TextRotation rotation, int length)
    {
        if (_count == 0) { return; }
        // Each of the three boundaries can split at most one nonoverlapping range.
        var mapped = new TextStyleRange[checked(_count + 3)];
        int written = 0;
        CopySegment(0, rotation.Start, 0);
        CopySegment(rotation.Split, rotation.End, rotation.Start - rotation.Split);
        CopySegment(rotation.Start, rotation.Split, rotation.End - rotation.Split);
        CopySegment(rotation.End, length, 0);
        _ranges = mapped;
        _count = written;

        void CopySegment(int start, int end, int delta)
        {
            for (int index = 0; index < _count; index++)
            {
                TextStyleRange range = _ranges[index];
                if (range.Start >= end) { break; }
                int first = Math.Max(start, range.Start);
                int last = Math.Min(end, range.Start + range.Length);
                if (first >= last) { continue; }
                first += delta;
                int size = last + delta - first;
                if (written > 0 && mapped[written - 1] is var previous &&
                    previous.Start + previous.Length == first && previous.Font == range.Font && previous.Color == range.Color)
                {
                    mapped[written - 1] = new(previous.Start, previous.Length + size, range.Font, range.Color);
                }
                else { mapped[written++] = new(first, size, range.Font, range.Color); }
            }
        }
    }
}
