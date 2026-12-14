using OneFont;

namespace SoloUI.Text;

// Only the view substitutes draft or masked content. The document keeps the sole committed text and selection offsets.
internal sealed class EditProjection : TextSource
{
    private readonly object _identity = new();
    private char[] _combined = [];
    private char[] _mask = [];
    private int[] _boundaries = [];
    private int _boundaryCount;
    private int _start;
    private int _end;
    private int _inserted;
    private int _caret;
    private int _length;
    private long _revision;
    private bool _password;
    private bool _flattened;

    internal bool Active => _password || _flattened || _inserted != 0;
    internal bool HasPreedit => _inserted != 0;
    public override int Length => _length;
    public override long Revision => _revision;
    public override string GetText() => new(CurrentText);

    internal override TextContentKey GetContentKey(int start, int length) => new(null, _identity, start, length);

    internal override ReadOnlySpan<char> ReadSpan(int depth, long ticket) => CurrentText;

    private ReadOnlySpan<char> CurrentText => (_password ? _mask : _combined).AsSpan(0, _length);

    internal void Update(TextDocument source, int start, int length, ReadOnlySpan<char> preedit, int cursor,
        bool password, bool singleLine)
    {
        _password = password;
        _flattened = singleLine && !password && (source.HasHardBreaks || HardLineBreak.Contains(preedit));
        _start = start;
        _end = start + length;
        _inserted = preedit.Length;
        _caret = start + Math.Clamp(cursor < 0 ? preedit.Length : cursor, 0, preedit.Length);
        _revision = checked(_revision + 1);
        if (!Active)
        {
            _length = 0;
            if (_combined.Length > 4096) { _combined = []; }
            if (_mask.Length > 4096) { _mask = []; }
            if (_boundaries.Length > 4096) { _boundaries = []; }
            return;
        }

        using var committed = source.Read();
        ReadOnlySpan<char> displayed = committed.Span;
        if (!preedit.IsEmpty || _flattened)
        {
            int replaced = preedit.IsEmpty ? 0 : length;
            int total = checked(committed.Length - replaced + preedit.Length);
            Ensure(ref _combined, total);
            displayed[..start].CopyTo(_combined);
            preedit.CopyTo(_combined.AsSpan(start));
            displayed[(start + replaced)..].CopyTo(_combined.AsSpan(start + preedit.Length));
            if (_flattened) { HardLineBreak.Flatten(_combined.AsSpan(0, total)); }
            displayed = _combined.AsSpan(0, total);
        }

        if (password)
        {
            BuildMask(displayed);
            if (!preedit.IsEmpty) { _combined.AsSpan(0, displayed.Length).Clear(); }
        }
        else
        {
            _length = displayed.Length;
        }
    }

    internal int ToDisplay(int offset, TextAffinity affinity)
    {
        if (_inserted != 0 && offset > _start)
        {
            offset = offset < _end ? _start : offset - (_end - _start) + _inserted;
        }
        return MaskIndex(offset, affinity);
    }

    internal int ToCommitted(int offset, TextAffinity affinity)
    {
        if (_password) { offset = _boundaries[Math.Clamp(offset, 0, _boundaryCount - 1)]; }
        if (_inserted == 0 || offset <= _start) { return offset; }
        if (offset < _start + _inserted) { return affinity == TextAffinity.Forward ? _end : _start; }
        return offset + (_end - _start) - _inserted;
    }

    internal int DisplayCaret(int offset, TextAffinity affinity)
        => HasPreedit ? MaskIndex(_caret, affinity) : ToDisplay(offset, affinity);

    internal (int Start, int Length) PreeditRange()
    {
        int start = MaskIndex(_start, TextAffinity.Backward);
        int end = MaskIndex(_start + _inserted, TextAffinity.Forward);
        return (start, end - start);
    }

    private int MaskIndex(int offset, TextAffinity affinity)
    {
        if (!_password) { return offset; }
        int found = Array.BinarySearch(_boundaries, 0, _boundaryCount, offset);
        if (found >= 0) { return found; }
        int next = ~found;
        return affinity == TextAffinity.Forward ? Math.Min(next, _boundaryCount - 1) : Math.Max(0, next - 1);
    }

    private void BuildMask(ReadOnlySpan<char> text)
    {
        int count = 0;
        int offset = 0;
        Ensure(ref _boundaries, 1);
        _boundaries[0] = 0;
        while (offset < text.Length)
        {
            offset += TextSegmentation.GetGraphemeLength(text[offset..]);
            Ensure(ref _boundaries, count + 2);
            _boundaries[++count] = offset;
        }

        _boundaryCount = count + 1;
        Ensure(ref _mask, count);
        _mask.AsSpan(0, count).Fill('\u2022');
        _length = count;
    }

    private static void Ensure<T>(ref T[] values, int length)
    {
        if (values.Length >= length) { return; }
        int growth = values.Length <= Array.MaxLength / 2 ? values.Length * 2 : values.Length;
        Array.Resize(ref values, Math.Max(length, Math.Max(32, growth)));
    }
}
