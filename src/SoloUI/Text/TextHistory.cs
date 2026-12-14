namespace SoloUI.Text;

// An editor uses a separate identity token so the document never retains the presenting control.
internal readonly record struct TextEditGroup(object? Origin, long Sequence)
{
    internal bool IsGrouped => Origin is not null && Sequence != 0;
}

// Contiguous payload works for both directions. Old completed records retire together to keep compaction amortized.
internal sealed class TextHistory
{
    private const int _maximumEntries = 128;
    private const int _maximumCharacters = 256 * 1024;
    private const int _maximumGroupedCharacters = 4096;
    private char[] _payload = [];
    private Entry[] _entries = [];
    private int _used;
    private int _count;
    private int _cursor;
    private TextEditGroup _lastGroup;

    internal bool CanReplay(bool redo) => redo ? _cursor < _count : _cursor > 0;

    internal static bool CanRecord(int removed, int inserted) => (long)removed + inserted <= _maximumCharacters;

    internal bool TryReplay(bool redo, out int start, out int remove, out ReadOnlySpan<char> insert, out TextRotation? rotation)
    {
        start = 0;
        remove = 0;
        insert = default;
        rotation = null;
        if (!CanReplay(redo)) { return false; }
        Entry entry = _entries[redo ? _cursor : _cursor - 1];
        if (entry.RotationSplit != 0)
        {
            var forward = new TextRotation(entry.Start, entry.RotationSplit, entry.Removed);
            rotation = redo ? forward : forward.Inverse;
            return true;
        }
        start = entry.Start;
        remove = redo ? entry.Removed : entry.Inserted;
        insert = redo
            ? _payload.AsSpan(entry.Offset + entry.Removed, entry.Inserted)
            : _payload.AsSpan(entry.Offset, entry.Removed);
        return true;
    }

    internal void Advance(bool redo)
    {
        _cursor += redo ? 1 : -1;
        _lastGroup = default;
    }

    internal void Record(int start, ReadOnlySpan<char> removed, ReadOnlySpan<char> inserted, TextEditGroup group)
    {
        if (!CanRecord(removed.Length, inserted.Length))
        {
            // Older offsets cannot be replayed through an edit whose inverse could not be retained.
            _cursor = _count = _used = 0;
            _lastGroup = default;
            return;
        }

        DiscardRedo();

        int length = removed.Length + inserted.Length;
        Join join = FindJoin(start, removed.Length, inserted.Length, group, length);
        MakeRoom(length, join);
        if (join == Join.None)
        {
            _entries[_count++] = new(start, _used, removed.Length, inserted.Length);
            removed.CopyTo(_payload.AsSpan(_used));
            inserted.CopyTo(_payload.AsSpan(_used + removed.Length));
        }
        else
        {
            Extend(start, removed, inserted, join);
        }

        _used += length;
        _cursor = _count;
        _lastGroup = group;
    }

    internal void RecordRotation(TextRotation rotation)
    {
        DiscardRedo();
        MakeRoom(0, Join.None);
        _entries[_count++] = new(rotation.Start, _used, rotation.End, 0, rotation.Split);
        _cursor = _count;
        _lastGroup = default;
    }

    private void DiscardRedo()
    {
        if (_cursor == _count) { return; }
        _count = _cursor;
        _used = _cursor == 0 ? 0 : _entries[_cursor - 1].End;
        _lastGroup = default;
    }

    private Join FindJoin(int start, int removed, int inserted, TextEditGroup group, int length)
    {
        if (_count == 0 || !group.IsGrouped || group != _lastGroup) { return Join.None; }
        Entry previous = _entries[_count - 1];
        // Repeated backspaces prepend to the last entry. Keep that work bounded even during a long key repeat.
        if (previous.Length > _maximumGroupedCharacters - length) { return Join.None; }
        if (removed == 0 && previous.Inserted > 0 && start == previous.Start + previous.Inserted) { return Join.AppendInserted; }
        if (inserted != 0 || previous.Inserted != 0) { return Join.None; }
        if (start == previous.Start) { return Join.AppendRemoved; }
        return start + removed == previous.Start ? Join.PrependRemoved : Join.None;
    }

    private void MakeRoom(int length, Join join)
    {
        if (_used > _maximumCharacters - length || (_count == _maximumEntries && join == Join.None))
        {
            int removable = join == Join.None ? _count : _count - 1;
            int drop = Math.Min(removable, Math.Max(1, _count / 4));
            while (drop < removable && _used - _entries[drop - 1].End > _maximumCharacters - length) { drop++; }
            int retiredCharacters = _entries[drop - 1].End;
            _count -= drop;
            _used -= retiredCharacters;
            _payload.AsSpan(retiredCharacters, _used).CopyTo(_payload);
            for (int index = 0; index < _count; index++)
            {
                Entry old = _entries[index + drop];
                _entries[index] = old with { Offset = old.Offset - retiredCharacters };
            }
        }

        if (_payload.Length < _used + length)
        {
            Array.Resize(ref _payload, Math.Min(_maximumCharacters, Math.Max(_used + length, Math.Max(64, _payload.Length * 2))));
        }
        if (_count == _entries.Length && join == Join.None)
        {
            Array.Resize(ref _entries, Math.Min(_maximumEntries, Math.Max(8, _entries.Length * 2)));
        }
    }

    private void Extend(int start, ReadOnlySpan<char> removed, ReadOnlySpan<char> inserted, Join join)
    {
        ref Entry previous = ref _entries[_count - 1];
        switch (join)
        {
            case Join.AppendInserted:
                inserted.CopyTo(_payload.AsSpan(_used));
                previous = previous with { Inserted = previous.Inserted + inserted.Length };
                break;
            case Join.AppendRemoved:
                removed.CopyTo(_payload.AsSpan(_used));
                previous = previous with { Removed = previous.Removed + removed.Length };
                break;
            case Join.PrependRemoved:
                _payload.AsSpan(previous.Offset, previous.Removed).CopyTo(_payload.AsSpan(previous.Offset + removed.Length));
                removed.CopyTo(_payload.AsSpan(previous.Offset));
                previous = previous with { Start = start, Removed = previous.Removed + removed.Length };
                break;
        }
    }

    private readonly record struct Entry(int Start, int Offset, int Removed, int Inserted, int RotationSplit = 0)
    {
        internal int Length => RotationSplit == 0 ? Removed + Inserted : 0;
        internal int End => Offset + Length;
    }

    private enum Join
    {
        None,
        AppendInserted,
        AppendRemoved,
        PrependRemoved,
    }
}
