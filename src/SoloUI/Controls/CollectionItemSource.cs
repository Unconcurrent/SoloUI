namespace SoloUI.Controls;

/// <summary>A read-only item source backed by a replaceable in-memory collection.</summary>
/// <typeparam name="TItem">The type of record.</typeparam>
public sealed class CollectionItemSource<TItem> : ItemSource
{
    private readonly Func<TItem, string> _text;
    private readonly Func<TItem, long> _key;
    private Published _published;
    private bool _preparing;

    internal CollectionItemSource(IEnumerable<TItem> items, Func<TItem, string> text, Func<TItem, long> key)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        _text = text;
        _key = key;
        _published = Prepare(items);
    }

    /// <summary>Replaces the collection in enumeration order, preserving the identity of surviving keys.</summary>
    /// <remarks>
    /// Keys must be unique in the replacement. Every long is a valid key. If enumeration or a selector fails,
    /// or a key is duplicated or text is null, the prior collection stays published. Call on the UI thread
    /// when attached to a view.
    /// </remarks>
    public void ReplaceItems(IEnumerable<TItem> items)
    {
        if (_preparing) { throw new InvalidOperationException("A collection or selector cannot also replace its item binding."); }
        _preparing = true;
        try { _published = Prepare(items); }
        finally { _preparing = false; }
        NotifyReset();
    }

    /// <summary>Gets the record at the given index in the current order.</summary>
    public TItem GetItem(int index) => _published.Entries[index].Item;

    /// <inheritdoc/>
    public override int Count => _published.Order.Count;

    /// <inheritdoc/>
    public override bool HasKeys => true;

    /// <inheritdoc/>
    public override string GetText(int index) => _published.Entries[index].Text;

    /// <inheritdoc/>
    public override long GetKey(int index) => _published.Order.GetKey(index);

    /// <inheritdoc/>
    public override int IndexOfKey(long key) => _published.Order.IndexOfKey(key);

    /// <inheritdoc/>
    public override IItemOrderSnapshot GetOrderSnapshot() => _published.Order;

    private Published Prepare(IEnumerable<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        int capacity = items.TryGetNonEnumeratedCount(out int count) ? count : 0;
        var entries = new List<Entry>(capacity);
        var keys = new List<long>(capacity);
        var positions = new Dictionary<long, int>(capacity);
        foreach (var item in items)
        {
            long key = _key(item);
            if (!positions.TryAdd(key, entries.Count))
            {
                throw new ArgumentException("Item keys must be unique.", nameof(items));
            }
            var text = _text(item) ?? throw new ArgumentException("Item text cannot be null.", nameof(items));
            entries.Add(new(item, text));
            keys.Add(key);
        }
        return new(entries, new(keys, positions));
    }

    private readonly record struct Entry(TItem Item, string Text);

    private sealed record Published(List<Entry> Entries, Order Order);

    private sealed class Order(List<long> keys, Dictionary<long, int> positions) : IItemOrderSnapshot
    {
        public int Count => keys.Count;
        public long GetKey(int index) => keys[index];
        public int IndexOfKey(long key) => positions.GetValueOrDefault(key, -1);
    }
}
