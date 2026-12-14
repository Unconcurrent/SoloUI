using System.Globalization;

namespace SoloUI.Controls;

public partial class DatePicker
{
    private DigitEntry _digits;
    private long _literalEntryGroup;

    private bool CommitDigits(ReadOnlySpan<char> text, TextInputDeliverySequence? delivery)
    {
        if (text.IsEmpty || _literalEntryGroup == Editing.EditGroup) { return false; }
        var selection = Surface?.TextSelection.GetMemberRange(Entry.SelectionMember);
        int caret = selection?.Active.Offset ?? Editing.CaretOffset;
        int anchor = selection?.Anchor.Offset ?? caret;
        bool digits = Format.ReadDigits(text, out ulong value, out int count);
        if (!digits && anchor == caret) { return false; }

        Span<DatePart> parts = stackalloc DatePart[3];
        int partCount = Format.ReadParts(Text, parts);
        int index = PartAt(parts[..partCount], caret);
        DatePart part = partCount == 0 ? default : parts[index];
        if (SelectionCrossesPart(anchor, caret, part))
        {
            // The shared editor replaces the whole selection. Keep appending in the same edit group
            // when the new text first becomes parseable with an incomplete final part.
            _literalEntryGroup = Editing.EditGroup;
            _digits = default;
            return false;
        }
        if (!digits || partCount == 0 || count > part.Capacity) { return false; }
        long revision = Document.Revision;
        bool continuing = _digits.Count != 0 && _digits.Revision == revision && _digits.Part == index
            && _digits.Caret == caret && _digits.Count + count <= part.Capacity;
        if (continuing)
        {
            ulong prefix = _digits.Value;
            for (int digit = 0; digit < count; digit++) { prefix *= 10; }
            value += prefix;
            count += _digits.Count;
        }
        else { Editing.EndEditGroup(); }

        string replacement = Format.LocalDigits(value.ToString(CultureInfo.InvariantCulture).PadLeft(count, '0'));
        bool changed = Editing.ReplaceRange(part.Start, part.Length, replacement, grouped: true, delivery);
        if (Document.Revision == revision + (changed ? 1 : 0))
        {
            _digits = new(Document.Revision, index, part.Start + replacement.Length, count, value);
        }
        return true;
    }

    private static bool SelectionCrossesPart(int anchor, int active, DatePart part) =>
        anchor != active && (part.Length == 0 || Math.Min(anchor, active) < part.Start
            || Math.Max(anchor, active) > part.Start + part.Length);

    private static int PartAt(ReadOnlySpan<DatePart> parts, int offset)
    {
        int index = 0;
        while (index + 1 < parts.Length && offset > parts[index].Start + parts[index].Length) { index++; }
        return index;
    }

    private readonly record struct DatePart(char Kind, int Start, int Length, int Capacity);

    private readonly record struct DigitEntry(long Revision, int Part, int Caret, int Count, ulong Value);
}
