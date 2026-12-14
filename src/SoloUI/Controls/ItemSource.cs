namespace SoloUI.Controls;

/// <summary>
/// The indexed data an item view shows (section 20): the item count, each item's text, optional stable keys, and the
/// notifications a view needs when the data changes.
/// </summary>
/// <remarks>
/// SoloUI calls a source on the UI thread only, and a view asks an item's text only when the item becomes visible or is
/// reported changed, keeping it while visible; painting and scrolling never call the source. Loading data is the
/// application's responsibility.
/// </remarks>
public abstract class ItemSource
{
    private readonly List<ItemSourceSubscription> _listeners = [];
    private IItemOrderSnapshot? _legacyOrder;
    private bool _legacyOrderRequested;

    internal int OrderVersion { get; private set; }
    internal int ContentVersion { get; private set; }

    /// <summary>Creates an immutable positional source with a fixed number of records.</summary>
    /// <param name="count">The number of records.</param>
    /// <param name="text">Optional synchronous text lookup for display and search.</param>
    /// <remarks>The position is the identity within this source. A replacement source has its own membership.</remarks>
    public static ItemSource FromCount(int count, Func<int, string>? text = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new PositionalItems(count, text);
    }

    /// <summary>Creates a replaceable in-memory binding with stable record identities.</summary>
    /// <typeparam name="TItem">The type of record.</typeparam>
    /// <param name="items">A stable indexed order, or a sequence to materialize. Do not mutate a published order.</param>
    /// <param name="text">Selects the non-null display and search text for a record.</param>
    /// <param name="key">Selects a unique stable key for a record.</param>
    /// <returns>A binding for a list or virtual item view.</returns>
    public static CollectionItemSource<TItem> FromItems<TItem>(IEnumerable<TItem> items, Func<TItem, string> text,
        Func<TItem, long> key) => new(items, text, key);

    /// <summary>Gets the number of items.</summary>
    public abstract int Count { get; }

    /// <summary>Gets whether items have stable keys, so a selection survives sorting and data changes.</summary>
    public virtual bool HasKeys => false;

    /// <summary>Gets the text shown for the item at <paramref name="index"/>.</summary>
    /// <param name="index">The item's position, from 0.</param>
    /// <returns>The text; never null.</returns>
    public abstract string GetText(int index);

    /// <summary>Gets the stable key of the item at <paramref name="index"/>, when <see cref="HasKeys"/> is true.</summary>
    /// <param name="index">The item's position, from 0.</param>
    /// <returns>The key; by default the position itself.</returns>
    public virtual long GetKey(int index) => index;

    /// <summary>Gets the position of the item with <paramref name="key"/>, or -1 when no item has it.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The position, or -1.</returns>
    public virtual int IndexOfKey(long key) => -1;

    /// <summary>Gets the fixed record order currently published by this binding, or null for position-only items.</summary>
    /// <remarks>
    /// A keyed provider can return its own persistent indexed order. The legacy adapter captures one key array per
    /// published order while snapshots are in use, and builds its inverse index on demand. This is linear in the
    /// membership at binding setup or change publication. Large sources should publish an indexed immutable snapshot.
    /// </remarks>
    /// <returns>The current order, which remains valid after the binding changes.</returns>
    public virtual IItemOrderSnapshot? GetOrderSnapshot()
    {
        if (!HasKeys) { return null; }
        _legacyOrderRequested = true;
        return _legacyOrder ??= new LegacyOrder(this);
    }

    /// <summary>
    /// Finds the first item from <paramref name="start"/>, among the next <paramref name="count"/>, whose text starts with
    /// <paramref name="prefix"/>, using an ordinal, case-insensitive comparison. Override this method for linguistic searches.
    /// </summary>
    /// <remarks>
    /// Views search in batches, one per dispatcher turn, so the window stays responsive; by default each batch reads the
    /// items' text. A source with an index, such as a database query or a sorted list, can override this to answer from it.
    /// </remarks>
    /// <param name="prefix">The typed text; never empty.</param>
    /// <param name="start">The first position to check, from 0.</param>
    /// <param name="count">How many positions from it to check, never past <see cref="Count"/>.</param>
    /// <returns>The position found, or -1.</returns>
    public virtual int FindPrefix(string prefix, int start, int count)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var end = Math.Min(Count, start + Math.Max(0, count));
        for (var index = Math.Max(0, start); index < end; index++)
        {
            if (GetText(index).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Tells the views that everything may have changed, as after reloading.</summary>
    protected void NotifyReset()
    {
        PublishOrder();
        Notify(0, static (listener, _) => listener.SourceReset(), orderChanged: true);
    }

    /// <summary>Tells the views the presentation order changed while its record membership stayed the same.</summary>
    protected void NotifyReordered()
    {
        PublishOrder();
        Notify(0, static (listener, _) => listener.SourceReordered(), orderChanged: true);
    }

    /// <summary>Tells the views that <paramref name="count"/> items were inserted at <paramref name="index"/>.</summary>
    /// <param name="index">The position of the first inserted item.</param>
    /// <param name="count">How many were inserted.</param>
    protected void NotifyInserted(int index, int count)
    {
        PublishOrder();
        Notify((index, count), static (listener, change) => listener.SourceInserted(change.index, change.count), orderChanged: true);
    }

    /// <summary>Tells the views that <paramref name="count"/> items were removed at <paramref name="index"/>.</summary>
    /// <param name="index">The position the first removed item had.</param>
    /// <param name="count">How many were removed.</param>
    protected void NotifyRemoved(int index, int count)
    {
        PublishOrder();
        Notify((index, count), static (listener, change) => listener.SourceRemoved(change.index, change.count), orderChanged: true);
    }

    /// <summary>Tells the views that <paramref name="count"/> items at <paramref name="index"/> changed their content.</summary>
    /// <param name="index">The position of the first changed item.</param>
    /// <param name="count">How many changed.</param>
    protected void NotifyChanged(int index, int count) =>
        Notify((index, count), static (listener, change) => listener.SourceChanged(change.index, change.count));

    private void Notify<T>(T change, Action<IItemSourceListener, T> apply, bool orderChanged = false)
    {
        ContentVersion++;
        var listeners = _listeners.ToArray();
        var failures = default(CleanupFailures);
        var version = OrderVersion;
        var previous = orderChanged ? unchecked(version - 1) : version;
        foreach (var listener in listeners)
        {
            if (version != OrderVersion) { break; }
            if (!listener.Active) { continue; }
            var incremental = listener.Version == previous;
            listener.Version = version;
            if (incremental)
            {
                failures.Capture((listener.Listener, apply, change), static state => state.apply(state.Listener, state.change));
            }
            else
            {
                // A newer reentrant change overtook an earlier notification. Recover from the published order.
                failures.Capture(listener.Listener, static target => target.SourceReset());
            }
        }

        // All views reconcile the published order before application handlers observe the result.
        foreach (var listener in listeners)
        {
            if (listener.Active && listener.Version == OrderVersion)
            {
                failures.Capture(listener, static target => target.Listener.PublishNotifications(target));
            }
        }

        failures.ThrowIfAny();
    }

    internal ItemSourceSubscription AddListener(IItemSourceListener listener)
    {
        var subscription = new ItemSourceSubscription(this, listener, OrderVersion);
        _listeners.Add(subscription);
        return subscription;
    }

    internal void RemoveListener(ItemSourceSubscription subscription)
    {
        subscription.Active = false;
        _listeners.Remove(subscription);
    }

    internal void PublishReorderIfUnchanged(int version)
    {
        if (version == OrderVersion) { NotifyReordered(); }
    }

    private void PublishOrder()
    {
        OrderVersion++;
        if (_legacyOrderRequested) { _legacyOrder = HasKeys ? new LegacyOrder(this) : null; }
    }

    private sealed class LegacyOrder : IItemOrderSnapshot
    {
        private readonly long[] _keys;
        private Dictionary<long, int>? _positions;

        internal LegacyOrder(ItemSource source)
        {
            _keys = new long[source.Count];
            for (var index = 0; index < _keys.Length; index++)
            {
                _keys[index] = source.GetKey(index);
            }
        }

        public int Count => _keys.Length;

        public long GetKey(int index) => _keys[index];

        public int IndexOfKey(long key) =>
            (_positions ??= MakePositions()).TryGetValue(key, out var index) ? index : -1;

        private Dictionary<long, int> MakePositions()
        {
            var indexByKey = new Dictionary<long, int>(_keys.Length);
            for (var index = 0; index < _keys.Length; index++)
            {
                indexByKey.Add(_keys[index], index);
            }
            return indexByKey;
        }
    }

    private sealed class PositionalItems(int count, Func<int, string>? text) : ItemSource, IItemOrderSnapshot
    {
        public override int Count => count;
        public override bool HasKeys => true;
        public override IItemOrderSnapshot GetOrderSnapshot() => this;
        public override string GetText(int index) => text?.Invoke(index) ?? string.Empty;
        public override long GetKey(int index) => (uint)index < (uint)count ? index : throw new ArgumentOutOfRangeException(nameof(index));
        public override int IndexOfKey(long key) => key >= 0 && key < count ? (int)key : -1;
    }
}

internal sealed class ItemSourceSubscription(ItemSource source, IItemSourceListener listener, int version)
{
    internal ItemSource Source { get; } = source;
    internal IItemSourceListener Listener { get; } = listener;
    internal bool Active { get; set; } = true;
    internal int Version { get; set; } = version;
    internal void Remove() => Source.RemoveListener(this);
}

/// <summary>What a view learns from its source.</summary>
internal interface IItemSourceListener
{
    void SourceReset();

    void SourceReordered();

    void SourceInserted(int index, int count);

    void SourceRemoved(int index, int count);

    void SourceChanged(int index, int count);

    void PublishNotifications(ItemSourceSubscription subscription);
}
