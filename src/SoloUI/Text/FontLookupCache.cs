namespace SoloUI.Text;

// These lookups are cheap on a hit. A bounded cold generation retires the old entries together.
internal sealed class FontLookupCache<TKey, TValue>(int maximumEntries, long maximumBytes, IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private readonly Dictionary<TKey, Entry> _entries = new(comparer);
    private long _bytes;
    private long _dependencyBytes;

    internal long RetainedBytes => _bytes - _dependencyBytes + (48L * (_entries.EnsureCapacity(0) - _entries.Count));

    internal bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            value = entry.Value;
            return true;
        }
        value = default;
        return false;
    }

    // Returns whether the previous generation was retired. An individually oversized result is never retained.
    internal bool Store(TKey key, TValue value, long metadata, long dependencies = 0)
    {
        if (_entries.Remove(key, out var previous))
        {
            _bytes -= previous.Bytes;
            _dependencyBytes -= previous.Dependencies;
        }
        long bytes = metadata + dependencies;
        if (bytes > maximumBytes) { return false; }
        bool retired = _entries.Count >= maximumEntries || _bytes > maximumBytes - bytes;
        if (retired) { Clear(); }
        _entries.Add(key, new(value, bytes, dependencies));
        _bytes += bytes;
        _dependencyBytes += dependencies;
        return retired;
    }

    internal void Clear()
    {
        _entries.Clear();
        _bytes = 0;
        _dependencyBytes = 0;
    }

    internal void RemoveWhere<TState>(TState state, Func<TKey, TState, bool> matches)
    {
        foreach (var (key, entry) in _entries)
        {
            if (!matches(key, state)) { continue; }
            _entries.Remove(key);
            _bytes -= entry.Bytes;
            _dependencyBytes -= entry.Dependencies;
        }
    }

    private readonly record struct Entry(TValue Value, long Bytes, long Dependencies);
}
