namespace SoloUI.Text;

// Immutable slices of the initial document and append-only edit pages.
// Typing at the same insertion point extends one slice without moving the tail.
internal sealed class TextPieces
{
    private readonly List<ReadOnlyMemory<char>> _parts = [];
    private char[] _page = [];
    private int _used;
    private int _last = -1;

    internal TextPieces(ReadOnlyMemory<char> initial)
    {
        if (!initial.IsEmpty) { _parts.Add(initial); }
    }

    private (int Index, int Offset) Locate(int offset)
    {
        for (int i = 0; i < _parts.Count; i++)
        {
            if (offset < _parts[i].Length) { return (i, offset); }
            offset -= _parts[i].Length;
        }
        ArgumentOutOfRangeException.ThrowIfNotEqual(offset, 0);
        return (_parts.Count, 0);
    }

    private int Split(int offset)
    {
        var (index, local) = Locate(offset);
        if (local == 0) { return index; }
        var part = _parts[index];
        _parts[index] = part[..local];
        _parts.Insert(index + 1, part[local..]);
        _last = -1;
        return index + 1;
    }

    internal void Replace(int start, int removed, ReadOnlySpan<char> inserted)
    {
        int index = Split(start);
        if (removed > 0)
        {
            int end = Split(start + removed);
            _parts.RemoveRange(index, end - index);
            _last = -1;
        }
        if (inserted.IsEmpty) { return; }
        if (_page.Length - _used < inserted.Length)
        {
            _page = new char[Math.Max(4096, inserted.Length)];
            _used = 0;
            _last = -1;
        }
        inserted.CopyTo(_page.AsSpan(_used));
        int length = inserted.Length;
        if (_last >= 0 && index == _last + 1)
        {
            length += _parts[_last].Length;
            _parts[_last] = _page.AsMemory(_used + inserted.Length - length, length);
        }
        else
        {
            _parts.Insert(index, _page.AsMemory(_used, length));
            _last = index;
        }
        _used += inserted.Length;
    }

    internal int FindBreak(int start)
    {
        var (part, offset) = Locate(start);
        while (part < _parts.Count)
        {
            var span = _parts[part++].Span[offset..];
            int found = HardLineBreak.Find(span, 0, out _);
            if (found < span.Length) { return start + found; }
            start += span.Length;
            offset = 0;
        }
        return start;
    }

    internal char At(int index)
    {
        var (part, offset) = Locate(index);
        return _parts[part].Span[offset];
    }

    internal ReadOnlySpan<char> Range(int start, int length, ref char[] scratch)
    {
        if (length == 0) { return []; }
        var (index, offset) = Locate(start);
        var part = _parts[index].Span[offset..];
        if (length <= part.Length) { return part[..length]; }
        if (scratch.Length < length) { scratch = new char[Math.Max(256, length)]; }
        CopyTo(start, scratch.AsSpan(0, length));
        return scratch.AsSpan(0, length);
    }

    internal void CopyTo(int start, Span<char> output)
    {
        var (index, offset) = Locate(start);
        while (!output.IsEmpty)
        {
            var source = _parts[index++].Span[offset..];
            int take = Math.Min(source.Length, output.Length);
            source[..take].CopyTo(output);
            output = output[take..];
            offset = 0;
        }
    }
}
