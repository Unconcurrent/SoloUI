namespace SoloUI.Controls;

/// <summary>A read-only item source backed by a replaceable in-memory collection.</summary>
/// <typeparam name="TItem">The type of record.</typeparam>
public sealed class CollectionItemSource<TItem> : ItemSource
{
    private readonly Func<TItem, string> _text;
    private readonly Func<TItem, long> _key;
    private Order _published;
    private bool _preparing;

    internal CollectionItemSource(IEnumerable<TItem> items, Func<TItem, string> text, Func<TItem, long> key)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        _text = text;
        _key = key;
        _published = new Order(items, text, key);
    }

    /// <summary>Replaces the collection in enumeration order, preserving the identity of surviving keys.</summary>
    /// <remarks>
    /// Keys must be unique. Selectors run on demand. If preparing previously observed positions fails,
    /// the prior collection stays published. Supply stable records in a new order. Call on the UI thread
    /// when attached to a view.
    /// </remarks>
    public void ReplaceItems(IEnumerable<TItem> items)
    {
        if (_preparing) { throw new InvalidOperationException("A collection or selector cannot also replace its item binding."); }
        _preparing = true;
        try
        {
            var replacement = new Order(items, _text, _key);
            replacement.ValidateObserved(_published);
            _published = replacement;
        }
        finally { _preparing = false; }
        NotifyReset();
    }

    /// <summary>Gets the record at the given index in the current order.</summary>
    public TItem GetItem(int index) => _published.Item(index);

    /// <inheritdoc/>
    public override int Count => _published.Count;

    /// <inheritdoc/>
    public override bool HasKeys => true;

    /// <inheritdoc/>
    public override string GetText(int index) => _published.Text(index);

    /// <inheritdoc/>
    public override long GetKey(int index) => _published.GetKey(index);

    /// <inheritdoc/>
    public override int IndexOfKey(long key) => _published.IndexOfKey(key);

    /// <inheritdoc/>
    public override IItemOrderSnapshot GetOrderSnapshot() => _published;

    internal void ValidateObserved(CollectionItemSource<TItem> previous) => _published.ValidateObserved(previous._published);

    private sealed class Order : IItemOrderSnapshot
    {
        private readonly IReadOnlyList<TItem> _items;
        private readonly Func<TItem, string> _format;
        private readonly Func<TItem, long> _key;
        private readonly Dictionary<int, long> _keys = [];
        private readonly Dictionary<long, int> _positions = [];
        private readonly Dictionary<int, string> _labels = [];
        private int _searched;

        public Order(IEnumerable<TItem> items, Func<TItem, string> format, Func<TItem, long> key)
        {
            ArgumentNullException.ThrowIfNull(items);
            // A single-pass enumeration has no random access. Keep its order without running selectors.
            _items = items as IReadOnlyList<TItem> ?? items.ToArray();
            _format = format;
            _key = key;
        }

        public int Count => _items.Count;
        public TItem Item(int index) => _items[index];

        public string Text(int index)
        {
            if (_labels.TryGetValue(index, out var label)) { return label; }
            GetKey(index);
            label = _format(Item(index)) ?? throw new ArgumentException("Item text cannot be null.");
            _labels.Add(index, label);
            return label;
        }

        public long GetKey(int index)
        {
            if (_keys.TryGetValue(index, out long key)) { return key; }
            key = _key(Item(index));
            if (!_positions.TryAdd(key, index)) { throw new ArgumentException("Item keys must be unique."); }
            _keys.Add(index, key);
            return key;
        }

        public int IndexOfKey(long key)
        {
            if (_positions.TryGetValue(key, out int found)) { return found; }
            while (_searched < Count)
            {
                int index = _searched;
                long current = GetKey(index);
                _searched++;
                if (current == key) { return index; }
            }
            return -1;
        }

        public void ValidateObserved(Order prior)
        {
            foreach (int index in prior._keys.Keys)
            {
                if (index < Count) { GetKey(index); }
            }
            foreach (int index in prior._labels.Keys)
            {
                if (index < Count) { Text(index); }
            }
        }
    }
}
