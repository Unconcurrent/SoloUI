namespace SoloUI.Controls;

/// <summary>A read-only, replaceable in-memory collection binding for one table and its columns.</summary>
/// <typeparam name="TRow">The type of record.</typeparam>
public sealed class TableItems<TRow> : TableSource
{
    private readonly Dictionary<TableColumn, int> _columnIndices;
    private readonly TableSelector<TRow>[] _selectors;
    private readonly Func<TRow, long>? _key;
    private TableItem<TRow>[] _initial = [];
    private TableValues[] _values = [];
    private Order _order = new([], null);
    private int _sortColumn = -1;
    private SortDirection _direction;
    private long _lastKey;
    private bool _preparing;

    internal TableItems(IEnumerable<TRow> items, TableColumns<TRow> builder, IReadOnlyList<TableColumn> columns, Func<TRow, long>? key)
    {
        ArgumentNullException.ThrowIfNull(columns);
        var declared = columns.ToArray();
        _selectors = new TableSelector<TRow>[declared.Length];
        _columnIndices = new(declared.Length);
        for (int index = 0; index < declared.Length; index++)
        {
            var column = declared[index];
            ArgumentNullException.ThrowIfNull(column);
            _selectors[index] = builder.SelectorOf(column);
            _columnIndices.Add(column, index);
        }
        Columns = Array.AsReadOnly(declared);
        _key = key;
        ReplaceItems(items);
    }

    /// <summary>Gets the declared columns to use as the table's initial columns.</summary>
    public IReadOnlyList<TableColumn> Columns { get; }

    /// <summary>Snapshots a replacement collection and keeps the last successful sort, if any.</summary>
    /// <remarks>
    /// With no explicit key, equal records retain their identity using the default equality comparer, pairing equal
    /// occurrences in enumeration order. With explicit keys, each key must be unique within the replacement.
    /// Selectors and cell formatting run before the replacement is published. If preparation fails, the previous rows,
    /// order and selection remain in place. Call on the UI thread when attached to a table.
    /// </remarks>
    public void ReplaceItems(IEnumerable<TRow> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        BeginPreparation();
        try
        {
            long lastKey = _lastKey;
            var replacement = Snapshot(items, ref lastKey);
            var values = new TableValues[_selectors.Length];
            for (int column = 0; column < values.Length; column++) { values[column] = _selectors[column].Prepare(replacement); }
            var order = PrepareOrder(replacement, values, _sortColumn, _direction);
            _initial = replacement;
            _values = values;
            _lastKey = lastKey;
            _order = order;
        }
        finally { _preparing = false; }
        NotifyReset();
    }

    private TableItem<TRow>[] Snapshot(IEnumerable<TRow> items, ref long lastKey)
    {
        var next = new List<TableItem<TRow>>(items.TryGetNonEnumeratedCount(out int count) ? count : 0);
        if (_key is { } readKey)
        {
            foreach (var item in items) { next.Add(new(readKey(item), item)); }
            return next.ToArray();
        }

        var first = new Dictionary<Identity, int>(_initial.Length);
        var successors = new int[_initial.Length];
        for (int index = _initial.Length - 1; index >= 0; index--)
        {
            var identity = new Identity(_initial[index].Value);
            successors[index] = first.GetValueOrDefault(identity, -1);
            first[identity] = index;
        }
        foreach (var item in items)
        {
            var identity = new Identity(item);
            if (first.TryGetValue(identity, out int index) && index >= 0)
            {
                next.Add(new(_initial[index].Key, item));
                first[identity] = successors[index];
            }
            else { next.Add(new(checked(++lastKey), item)); }
        }
        return next.ToArray();
    }

    private void BeginPreparation()
    {
        if (_preparing) { throw new InvalidOperationException("A collection or selector cannot also change its table binding."); }
        _preparing = true;
    }

    /// <inheritdoc/>
    public override int Count => _order.Count;

    /// <inheritdoc/>
    public override bool HasKeys => true;

    /// <inheritdoc/>
    public override IItemOrderSnapshot GetOrderSnapshot() => _order;

    /// <inheritdoc/>
    public override long GetKey(int index) => _order.GetKey(index);

    /// <inheritdoc/>
    public override int IndexOfKey(long key) => _order.IndexOfKey(key);

    /// <inheritdoc/>
    public override string GetCell(int row, int column) =>
        (uint)column < (uint)_values.Length ? _values[column].Text(_order.SourcePosition(row)) : string.Empty;

    internal override bool UsesPositionalColumns => false;

    internal override int SourceColumn(TableColumn column, int position) => _columnIndices.GetValueOrDefault(column, -1);

    /// <inheritdoc/>
    public override ValueTask SortAsync(int column, SortDirection direction)
    {
        if (!Enum.IsDefined(direction)) { throw new ArgumentOutOfRangeException(nameof(direction)); }
        if ((uint)column >= (uint)_selectors.Length || direction != SortDirection.None && !Columns[column].Sortable)
        {
            return ValueTask.FromException(new NotSupportedException("This collection column does not support sorting."));
        }
        BeginPreparation();
        try
        {
            _order = PrepareOrder(_initial, _values, column, direction);
            _sortColumn = direction == SortDirection.None ? -1 : column;
            _direction = direction;
        }
        finally { _preparing = false; }
        NotifyReordered();
        return default;
    }

    private static Order PrepareOrder(TableItem<TRow>[] input, TableValues[] values, int column, SortDirection direction) =>
        new(input, direction == SortDirection.None ? null : values[column].Sort(direction));

    private readonly record struct Identity(TRow Value);

    private sealed class Order : IItemOrderSnapshot
    {
        private readonly Dictionary<long, int> _positions;
        private readonly long[] _keys;
        private readonly int[]? _order;

        internal Order(TableItem<TRow>[] entries, int[]? order)
        {
            _order = order;
            _keys = new long[entries.Length];
            _positions = new(entries.Length);
            for (int index = 0; index < entries.Length; index++)
            {
                long key = entries[SourcePosition(index)].Key;
                _keys[index] = key;
                if (!_positions.TryAdd(key, index))
                {
                    throw new ArgumentException("Table record keys must be unique.", nameof(entries));
                }
            }
        }

        internal int SourcePosition(int index) => _order is null ? index : _order[index];
        public int Count => _keys.Length;
        public long GetKey(int index) => _keys[index];
        public int IndexOfKey(long key) => _positions.GetValueOrDefault(key, -1);
    }
}

internal readonly record struct TableItem<TRow>(long Key, TRow Value);
