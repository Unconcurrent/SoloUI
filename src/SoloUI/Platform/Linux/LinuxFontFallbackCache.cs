namespace SoloUI.Platform.Linux;

// Cache prepared descriptors separately from the native sets needed to extend them.
internal sealed class LinuxFontFallbackCache(Func<FontQuery, ISortedFontFaces?> open) : IDisposable
{
    private const int _maximumQueries = 128;
    private const long _managedBudget = 1024 * 1024;
    private const int _nativeCapacity = 8;

    private readonly Dictionary<FontQuery, LinkedListNode<Order>> _index = [];
    private readonly LinkedList<Order> _recent = [];
    private readonly List<Order> _native = new(_nativeCapacity);
    private long _managedBytes;
    private bool _disposed;

    internal long RetainedBytes
    {
        get
        {
            long bytes = _managedBytes;
            foreach (var order in _native) { bytes += order.Source?.RetainedBytes ?? 0; }
            return bytes;
        }
    }

    internal FontFallbackCandidates Candidates(FontQuery query) => new([], new QueryView(this, query));

    private bool TryGetAt(FontQuery query, int index, out SystemFontFace face)
    {
        if (_disposed)
        {
            face = default;
            return false;
        }

        var order = GetOrder(query);
        if (order.NeedsMore(index)) { Extend(order, index); }
        return order.TryGetAt(index, out face);
    }

    private Order GetOrder(FontQuery query)
    {
        if (_recent.First is { } first && first.Value.Query == query) { return first.Value; }
        if (_index.TryGetValue(query, out var known))
        {
            _recent.Remove(known);
            _recent.AddFirst(known);
            return known.Value;
        }

        var order = new Order(query);
        _index.Add(query, _recent.AddFirst(order));
        _managedBytes += order.ManagedBytes;
        Trim();
        return order;
    }

    private void Extend(Order order, int index)
    {
        long before = order.ManagedBytes;
        if (order.Source is null)
        {
            if (_native.Count == _nativeCapacity) { ReleaseNative(_native[^1]); }
            order.Open(open(order.Query));
        }

        // A read of a cached prefix never opens or keeps a native set alive.
        _native.Remove(order);
        try
        {
            order.ReadThrough(index);
        }
        finally
        {
            if (order.Source is not null) { _native.Insert(0, order); }
            _managedBytes += order.ManagedBytes - before;
            Trim();
        }
    }

    private void Trim()
    {
        // An individually oversized order stays available to the active search only.
        while (_recent.Count > 1 && (_recent.Count > _maximumQueries || _managedBytes > _managedBudget))
        {
            if (_recent.Last is { } oldest) { Remove(oldest); }
        }
    }

    private void EndSearch(FontQuery query)
    {
        if (_managedBytes > _managedBudget && _index.TryGetValue(query, out var order)) { Remove(order); }
    }

    private void Remove(LinkedListNode<Order> node)
    {
        var order = node.Value;
        ReleaseNative(order);
        _managedBytes -= order.ManagedBytes;
        _index.Remove(order.Query);
        _recent.Remove(node);
    }

    private void ReleaseNative(Order order)
    {
        _native.Remove(order);
        order.ReleaseNative();
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var order in _native) { order.ReleaseNative(); }
        _native.Clear();
        _index.Clear();
        _recent.Clear();
        _managedBytes = 0;
    }

    private sealed class QueryView(LinuxFontFallbackCache owner, FontQuery query) : IFontFallbackOrder
    {
        public bool TryGetAt(int index, out SystemFontFace face) => owner.TryGetAt(query, index, out face);
        public void EndSearch() => owner.EndSearch(query);
    }

    private sealed class Order(FontQuery query)
    {
        private readonly List<SystemFontFace> _prefix = [];
        private HashSet<SystemFontFace>? _seen;
        private long _descriptorBytes;
        private int _position;
        private bool _complete;

        internal FontQuery Query { get; } = query;
        internal ISortedFontFaces? Source { get; private set; }

        internal long ManagedBytes => 160 + (2L * (Query.Family.Length + (Query.Language?.Length ?? 0)))
            + _descriptorBytes + (24L * (_prefix.Capacity - _prefix.Count)) + (32L * (_seen?.Capacity ?? 0));

        internal bool NeedsMore(int index) => !_complete && index >= _prefix.Count;

        internal void Open(ISortedFontFaces? source)
        {
            if (source is null)
            {
                _complete = true;
                _seen = null;
                return;
            }

            // Each resume uses the same immutable FcConfig and same untrimmed request order.
            source.Position = _position;
            Source = source;
            _seen ??= [];
        }

        internal void ReadThrough(int index)
        {
            while (index >= _prefix.Count && Source is { } source && _seen is { } seen)
            {
                if (!source.TryReadNext(out var next))
                {
                    ReleaseNative();
                    _complete = true;
                    _seen = null;
                    break;
                }
                if (!seen.Add(next)) { continue; }
                _prefix.Add(next);
                _descriptorBytes += FontFallbackCandidates.DescriptorBytes(next);
            }
        }

        internal bool TryGetAt(int index, out SystemFontFace face)
        {
            if (index < _prefix.Count)
            {
                face = _prefix[index];
                return true;
            }
            face = default;
            return false;
        }

        internal void ReleaseNative()
        {
            if (Source is not { } source) { return; }
            Source = null;
            _position = source.Position;
            source.Dispose();
        }
    }
}

internal interface ISortedFontFaces : IDisposable
{
    long RetainedBytes { get; }
    int Position { get; set; }
    bool TryReadNext(out SystemFontFace face);
}
