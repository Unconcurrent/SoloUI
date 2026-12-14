namespace SoloUI.Text;

internal sealed class TextRunCache(FontRegistry registry, int maximumEntries, long maximumBytes)
{
    private readonly TextRunBuilder _builder = new(registry);
    private readonly TextLruCache<Key, TextRunBuffer> _cache = new(maximumEntries, maximumBytes, static () => new(),
        spareSize: static buffer => buffer.CapacityBytes + 128, maximumSpareBytes: 1024 * 1024);
    private char[] _characters = [];

    internal long Generation => registry.Generation;

    internal TextLruCache<Key, TextRunBuffer>.Lease Acquire(scoped TextInput input, int start, int length, Font font,
        char suffix = '\0')
    {
        TextContentKey text = input.Key with { Start = input.Key.Start + start, Length = length };
        Key key = new(text, suffix, font, registry.Generation, input.TabularDigits);
        if (_cache.TryAcquire(key, out var cached, input.Revision, input.RowBatch)) { return cached; }
        var lease = _cache.AcquireForBuild(key, input.RowBatch);
        bool complete = false;
        try
        {
            BuildInto(input, start, length, font, lease.Value, suffix);
            key = key with { Generation = registry.Generation };
            _cache.Publish(key, lease, lease.Value.CapacityBytes + ((long)(text.Text?.Length ?? 0) * 2) + 128, input.Revision);
            complete = true;
            return lease;
        }
        finally
        {
            if (!complete) { lease.Dispose(); }
        }
    }

    internal void BuildInto(scoped TextInput input, int start, int length, Font font, TextRunBuffer destination, char suffix = '\0')
    {
        ReadOnlySpan<char> source = input.Characters.Slice(start, length);
        if (suffix != '\0')
        {
            if (_characters.Length < length + 1) { Array.Resize(ref _characters, Math.Max(length + 1, _characters.Length * 2)); }
            source.CopyTo(_characters);
            _characters[length] = suffix;
            source = _characters.AsSpan(0, length + 1);
        }
        _builder.BuildInto(source, font, destination, input.Key.Start + start, input.Styles, input.TabularDigits);
    }

    internal readonly record struct Key(TextContentKey Text, char Suffix, Font Font, long Generation, bool TabularDigits);
}
