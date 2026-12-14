namespace SoloUI.Text;

internal sealed class TextLruCache<TKey, TValue>(int maximumEntries, long maximumBytes, Func<TValue> create,
    int maximumSpares = 4, Func<TValue, long>? retainedSize = null, Func<TValue, long>? spareSize = null,
    long? maximumSpareBytes = null)
    where TKey : notnull where TValue : class
{
    private readonly Dictionary<TKey, Entry> _entries = [];
    private readonly List<Entry> _spares = new(4);
    private readonly Dictionary<object, RowPartition> _rowPartitions = [];
    private EntryList _general;
    private long _bytes;
    private long _spareBytes;
    private long _largest;
    private long _recency;

    internal bool TryAcquire(TKey key, out Lease lease, long revision = 0, RowTextBatch? batch = null)
    {
        if (!_entries.TryGetValue(key, out Entry? entry) || entry.Revision != revision) { lease = default; return false; }
        RemoveFromOrder(entry);
        // General text or another presentation may still need this entry after its original owner moves away.
        if (entry.Batch != batch)
        {
            entry.Rows = null;
            entry.Batch = null;
        }
        AddToOrder(entry);
        entry.Pins++;
        lease = new(this, entry);
        return true;
    }

    internal Lease AcquireForBuild(TKey key, RowTextBatch? batch = null)
    {
        RowPartition? rows = null;
        if (batch is not null)
        {
            object identity = batch.RecyclingGroup ?? (object)batch;
            if (!_rowPartitions.TryGetValue(identity, out rows)) { rows = new(identity); }
        }
        Entry? entry = null;
        if (_entries.TryGetValue(key, out Entry? replaced) && replaced.Pins == 0)
        {
            Remove(replaced);
            entry = replaced;
        }
        else if (_spares.Count != 0)
        {
            entry = TakeSpare();
        }
        else if (rows is not null)
        {
            entry = rows.OldestReusable();
            if (entry is not null) { Remove(entry); }
        }
        if (entry is null && (_entries.Count >= maximumEntries || _bytes + _largest > maximumBytes))
        {
            entry = OldestAvailable();
            if (entry is not null) { Remove(entry); }
        }

        entry ??= new(key, create());
        entry.Key = key;
        entry.Pins = 1;
        entry.Rows = rows;
        entry.Batch = batch;
        entry.RowUse = 0;
        entry.PriorRowUse = 0;
        return new(this, entry);
    }

    internal void Publish(TKey key, Lease lease, long bytes, long revision = 0)
    {
        Entry entry = lease.Entry;
        entry.Key = key;
        entry.Bytes = bytes;
        if (bytes > maximumBytes) { return; }
        // A different revision may still be borrowed by another synchronous consumer.
        if (_entries.TryGetValue(key, out Entry? replaced))
        {
            if (replaced.Pins != 0) { return; }
            Remove(replaced);
            Spare(replaced);
        }
        if (maximumSpareBytes is null) { TrimSparesTo(maximumBytes - _bytes - bytes); }
        while (_entries.Count >= maximumEntries || _bytes + bytes > maximumBytes)
        {
            Entry? previous = OldestAvailable();
            if (previous is null) { return; }
            Remove(previous);
            Spare(previous, bytes);
        }

        _entries.Add(key, entry);
        entry.Revision = revision;
        entry.Cached = true;
        _bytes += bytes;
        _largest = Math.Max(_largest, bytes);
        AddToOrder(entry);
    }

    private Entry? OldestAvailable()
    {
        Entry? oldest = null;
        foreach (var (_, rows) in _rowPartitions)
        {
            if (rows.Entries.OldestAvailable() is { } candidate && (oldest is null || candidate.Recency < oldest.Recency))
            {
                oldest = candidate;
            }
        }
        return oldest ?? _general.OldestAvailable();
    }

    private void AddToOrder(Entry entry)
    {
        entry.Recency = ++_recency;
        if (entry.Rows is { } rows)
        {
            if (rows.Entries.Count == 0)
            {
                if (_rowPartitions.TryGetValue(rows.Identity, out var current)) { entry.Rows = rows = current; }
                else { _rowPartitions.Add(rows.Identity, rows); }
            }
            RowPartition.Touch(entry);
            rows.Entries.AddFirst(entry);
        }
        else { _general.AddFirst(entry); }
    }

    private void RemoveFromOrder(Entry entry)
    {
        if (entry.Rows is { } rows)
        {
            rows.Entries.Remove(entry);
            if (rows.Entries.Count == 0) { _rowPartitions.Remove(rows.Identity); }
        }
        else { _general.Remove(entry); }
    }

    private void Release(Entry entry)
    {
        if (entry.Pins <= 0) { throw new InvalidOperationException("The text buffer is no longer borrowed."); }
        entry.Pins--;
        if (entry.Pins == 0 && entry.Cached && retainedSize is not null)
        {
            RefreshSize(entry);
            return;
        }
        if (entry.Pins == 0 && !entry.Cached) { Spare(entry); }
    }

    private void RefreshSize(Entry entry)
    {
        long bytes = retainedSize is { } measure ? measure(entry.Value) : entry.Bytes;
        _bytes += bytes - entry.Bytes;
        entry.Bytes = bytes;
        if (bytes <= maximumBytes) { _largest = Math.Max(_largest, bytes); }
        if (maximumSpareBytes is null) { TrimSparesTo(maximumBytes - _bytes); }
        while (_bytes > maximumBytes)
        {
            Entry? previous = OldestAvailable();
            if (previous is null) { break; }
            Remove(previous);
            Spare(previous);
        }
    }

    private void Spare(Entry entry, long reserve = 0)
    {
        entry.Key = default;
        entry.Rows = null;
        entry.Batch = null;
        var measure = spareSize ?? retainedSize;
        long bytes = measure is not null ? measure(entry.Value) : entry.Bytes;
        long budget = maximumSpareBytes ?? (maximumBytes - _bytes - reserve);
        if (_spares.Count >= maximumSpares || bytes > budget - _spareBytes) { return; }
        entry.Bytes = bytes;
        _spareBytes += bytes;
        _spares.Add(entry);
    }

    private Entry TakeSpare()
    {
        Entry entry = _spares[^1];
        _spares.RemoveAt(_spares.Count - 1);
        _spareBytes -= entry.Bytes;
        return entry;
    }

    private void TrimSparesTo(long limit)
    {
        while (_spares.Count != 0 && _spareBytes > limit) { TakeSpare(); }
    }

    private void Remove(Entry entry)
    {
        RemoveFromOrder(entry);
        _entries.Remove(entry.RequiredKey);
        _bytes -= entry.Bytes;
        entry.Cached = false;
    }

    internal sealed class RowPartition(object identity)
    {
        internal object Identity { get; } = identity;
        internal EntryList Entries;

        internal static void Touch(Entry entry)
        {
            if (entry.Batch is not { } batch) { return; }
            if (entry.RowUse == batch.Completed) { entry.PriorRowUse = entry.RowUse; }
            entry.RowUse = batch.Active;
        }

        internal Entry? OldestReusable()
        {
            Entry? entry = Entries.Last;
            if (Identity is TextRecyclingGroup)
            {
                // Entries in a rich viewport still protect each presentation's active and completed text.
                while (entry is not null && IsProtected(entry)) { entry = entry.Previous; }
                return entry;
            }
            // Keep recently exposed layouts within the existing global cache budget for direction reversals.
            if (Identity is RowTextBatch batch && Entries.Count < batch.KeepEntries) { return null; }
            return entry is not null && !IsProtected(entry) ? entry : null;
        }

        private static bool IsProtected(Entry entry) => entry.Pins != 0 || entry.Batch is { } batch
            && (Matches(batch.Active, entry.RowUse) || Matches(batch.Completed, entry.RowUse)
                || Matches(batch.Completed, entry.PriorRowUse));

        private static bool Matches(long batchVersion, long rowUse) => batchVersion != 0 && batchVersion == rowUse;
    }

    internal struct EntryList
    {
        private Entry? _first;
        private Entry? _last;

        internal int Count { get; private set; }
        internal readonly Entry? Last => _last;

        internal readonly Entry? OldestAvailable()
        {
            Entry? entry = _last;
            while (entry is not null && entry.Pins != 0) { entry = entry.Previous; }
            return entry;
        }

        internal void Remove(Entry entry)
        {
            if (entry.Previous is { } previous) { previous.Next = entry.Next; }
            else { _first = entry.Next; }
            if (entry.Next is { } next) { next.Previous = entry.Previous; }
            else { _last = entry.Previous; }
            entry.Previous = null;
            entry.Next = null;
            Count--;
        }

        internal void AddFirst(Entry entry)
        {
            entry.Next = _first;
            if (_first is { } first) { first.Previous = entry; }
            else { _last = entry; }
            _first = entry;
            Count++;
        }
    }

    internal sealed class Entry(TKey key, TValue value)
    {
        internal TKey? Key { get; set; } = key;
        internal TKey RequiredKey => Key is { } current ? current : throw new InvalidOperationException("No text cache key.");
        internal TValue Value { get; } = value;
        internal long Bytes { get; set; }
        internal long Revision { get; set; }
        internal int Pins { get; set; }
        internal bool Cached { get; set; }
        internal RowPartition? Rows { get; set; }
        internal RowTextBatch? Batch { get; set; }
        internal long RowUse { get; set; }
        internal long PriorRowUse { get; set; }
        internal long Recency { get; set; }
        internal Entry? Previous { get; set; }
        internal Entry? Next { get; set; }
    }

    internal readonly ref struct Lease(TextLruCache<TKey, TValue> owner, Entry entry)
    {
        internal Entry Entry => entry;
        internal TValue Value => entry.Value;

        internal Pin Retain()
        {
            entry.Pins++;
            return new(owner, entry);
        }

        public void Dispose() => owner.Release(entry);
    }

    // A visual holds this across one synchronous Prepare and Measure/Paint pair. It never becomes public frame state.
    internal struct Pin(TextLruCache<TKey, TValue> owner, Entry entry)
    {
        private TextLruCache<TKey, TValue>? _owner = owner;
        private Entry? _entry = entry;

        internal readonly TValue Value => _entry is { } value
            ? value.Value : throw new InvalidOperationException("The prepared layout is not borrowed.");

        internal void Dispose()
        {
            if (_entry is not { } value) { return; }
            var cache = _owner ?? throw new InvalidOperationException("The prepared layout has no cache owner.");
            _entry = null;
            _owner = null;
            cache.Release(value);
        }
    }
}
