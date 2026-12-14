namespace SoloUI.Controls;

/// <summary>Owns shared keyed records independently of the order in which each table shows them.</summary>
public abstract class TableRecordSource
{
    private readonly List<WeakReference<RecordBinding>> _views = [];

    internal static bool HasFixedColumnReads(TableSource? source) => source is RecordBinding;

    internal string ReadAvailableResizeText(long key) => GetRecordText(key);

    /// <summary>Creates a distinct ordered binding with the source's initial record order.</summary>
    /// <returns>A binding with its own order and pending queries.</returns>
    public TableSource CreateView() => CreateView(GetInitialOrder());

    /// <summary>Creates an independent binding over an available, fixed order of records from this source.</summary>
    /// <param name="order">The initial membership and order, such as the result of a filtered query.</param>
    /// <returns>A binding that shares the source's field values and saves.</returns>
    public TableSource CreateView(IItemOrderSnapshot order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var view = new RecordBinding(this, order);
        _views.Add(new(view));
        return view;
    }

    /// <summary>Gets the default fixed membership and order for a new binding.</summary>
    protected abstract IItemOrderSnapshot GetInitialOrder();

    /// <summary>Reads the text used to search for an available record.</summary>
    protected abstract string GetRecordText(long recordKey);

    /// <summary>Proposes an order for one binding while the current order remains usable.</summary>
    /// <remarks>Return the same record membership in the proposed order. The binding commits a winning proposal.</remarks>
    protected virtual ValueTask<Result<IItemOrderSnapshot, Exception>> QuerySortAsync(
        IItemOrderSnapshot current, TableField field, SortDirection direction, CancellationToken cancellationToken) =>
        new(new Result<IItemOrderSnapshot, Exception>(new NotSupportedException("This record source does not support sorting.")));

    /// <summary>Notifies the bindings showing an existing record after an independent value change.</summary>
    protected void NotifyRecordChanged(long recordKey) => PublishRecordChanged(recordKey);

    internal void PublishRecordChanged(long key)
    {
        var failures = default(CleanupFailures);
        for (var index = _views.Count - 1; index >= 0; index--)
        {
            if (_views[index].TryGetTarget(out var view))
            {
                failures.Capture((view, key), static state => state.view.RecordChanged(state.key));
            }
            else { _views.RemoveAt(index); }
        }
        failures.ThrowIfAny();
    }

    private sealed class RecordBinding(TableRecordSource source, IItemOrderSnapshot initial) : TableSource
    {
        private IItemOrderSnapshot _order = initial;
        private ConfirmedFieldSort _sort;
        private long _request;

        public override TableRecordSource RecordSource => source;

        internal override ConfirmedFieldSort? PublishedFieldSort => _sort;

        public override int Count => _order.Count;

        public override bool HasKeys => true;

        public override IItemOrderSnapshot GetOrderSnapshot() => _order;

        public override long GetKey(int index) => _order.GetKey(index);

        public override int IndexOfKey(long key) => _order.IndexOfKey(key);

        public override string GetText(int index) => source.GetRecordText(GetKey(index));

        public override string GetCell(int row, int column) => column == 0 ? GetText(row) : string.Empty;

        public override ValueTask<Result<Exception>> SortAsync(
            TableField field, SortDirection direction, CancellationToken cancellationToken = default) =>
            SortAsync(field, direction, origin: null, cancellationToken);

        internal override ValueTask<Result<Exception>> SortFromHeaderAsync(TableField field, SortDirection direction, object origin) =>
            SortAsync(field, direction, origin, CancellationToken.None);

        private ValueTask<Result<Exception>> SortAsync(
            TableField field, SortDirection direction, object? origin, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(field);
            if (field.Owner != source) { throw new ArgumentException("The field belongs to another record source.", nameof(field)); }
            if (!Enum.IsDefined(direction)) { throw new ArgumentOutOfRangeException(nameof(direction)); }
            return PublishQueryAsync((order, token) => source.QuerySortAsync(order, field, direction, token), new(field, direction, origin),
                cancellationToken);
        }

        public override ValueTask<Result<Exception>> QueryOrderAsync(
            Func<IItemOrderSnapshot, CancellationToken, ValueTask<Result<IItemOrderSnapshot, Exception>>> query,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(query);
            return PublishQueryAsync(query, sort: null, cancellationToken);
        }

        private async ValueTask<Result<Exception>> PublishQueryAsync(
            Func<IItemOrderSnapshot, CancellationToken, ValueTask<Result<IItemOrderSnapshot, Exception>>> query,
            ConfirmedFieldSort? sort, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
            var request = ++_request;
            var before = _order;
            var proposed = await query(before, cancellationToken);
            if (request != _request || cancellationToken.IsCancellationRequested)
            {
                return new(new OperationCanceledException("The query no longer owns the binding.", cancellationToken));
            }
            if (!proposed.IsSuccess) { return new(proposed.Error); }
            var next = proposed.Value;
            bool valid = PreparedItemOrder.IsValid(next, next.Count, sort.HasValue ? before : null, cancellationToken);
            if (request != _request || cancellationToken.IsCancellationRequested)
            {
                return new(new OperationCanceledException("The query no longer owns the binding.", cancellationToken));
            }
            if (!valid) { return new(new InvalidOperationException("The query produced an invalid order for this binding.")); }

            _order = next;
            _sort = sort is { Direction: not SortDirection.None } confirmed ? confirmed : default;
            if (sort.HasValue) { NotifyReordered(); }
            else { NotifyReset(); }
            return default;
        }

        internal void RecordChanged(long key)
        {
            var row = IndexOfKey(key);
            if (row >= 0) { NotifyChanged(row, 1); }
        }
    }
}
