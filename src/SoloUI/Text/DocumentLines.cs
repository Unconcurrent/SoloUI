namespace SoloUI.Text;

// The document and every view of it share hard-line positions. A range adjustment is
// stored as a prefix sum so an edit at the beginning does not rewrite all later offsets.
internal sealed class DocumentLines
{
    private readonly List<int> _starts = [];
    private int[] _changes = [];

    internal int Count => _starts.Count;
    internal int this[int index] => _starts[index] + Prefix(index);

    internal DocumentLines(ReadOnlySpan<char> text)
    {
        int start = 0;
        while (true)
        {
            _starts.Add(start);
            int end = HardLineBreak.Find(text, start, out int length);
            if (length == 0) { return; }
            start = end + length;
        }
    }

    internal int LineAt(int offset)
    {
        int low = 0;
        int high = Count;
        while (low + 1 < high)
        {
            int mid = low + ((high - low) / 2);
            if (this[mid] <= offset) { low = mid; }
            else { high = mid; }
        }
        return low;
    }

    internal bool Update(ReadOnlySpan<char> before, int start, int removed, ReadOnlySpan<char> inserted)
    {
        if (HardLineBreak.Contains(inserted) || HardLineBreak.Contains(before.Slice(start, removed))
            || (start > 0 && before[start - 1] == '\r' && start + removed < before.Length && before[start + removed] == '\n'))
        {
            return false;
        }
        int delta = inserted.Length - removed;
        if (delta != 0)
        {
            if (_changes.Length == 0) { _changes = new int[Count]; }
            for (int i = LineAt(start) + 1; i < Count; i += i & -i) { _changes[i] += delta; }
        }
        return true;
    }

    private int Prefix(int index)
    {
        int shift = 0;
        if (_changes.Length != 0)
        {
            for (int i = index; i > 0; i -= i & -i) { shift += _changes[i]; }
        }
        return shift;
    }
}
