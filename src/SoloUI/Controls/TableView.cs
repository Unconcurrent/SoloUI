using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Design: TableView.
// Look: Header 24 high, Card fill, 1 px Border line below, header text SmallFont semibold with FieldPadding and 1 px
//   Border lines between columns; the sorted column shows a SmallIconSize chevron-down or chevron-up at its end. Rows
//   RowHeight high with FieldPadding in cells and no row lines; numbers right-aligned in tabular figures. Row hover,
//   selection and focus as in ListView; the edited cell shows the editor's own field look. SPECIFICATION.md wins on
//   any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Dragging within 3 of a header line resizes that column with the horizontal resize cursor, double click
//   there fits it to content; clicking a header sorts, again reverses. F2 or typing starts editing the focused cell,
//   Enter commits and moves down, Escape cancels, Tab moves to the next cell. Millions of rows paint only visible
//   rows.
/// <summary>A painted table of rows read from a <see cref="TableSource"/>, in resizable, sortable columns (section 20).</summary>
/// <remarks>
/// Only visible rows are read and painted, so millions of rows create no control per row or cell. Sorting is the source's
/// work: the view asks for it, keeps the old order until it completes, and finds the selected rows again by their keys.
/// Sort requests reach the source one at a time, in order, and a request made while another runs replaces any still
/// waiting, so the newest request decides the order the rows end in and the sort the header shows.
/// </remarks>
public partial class TableView : ItemView
{
    private const float _headerHeight = 24;

    private readonly List<TableColumn> _columns = [];
    private int _columnStructure;
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, Visible = false };
    private double[] _columnStarts = [0];
    private int[] _drawableColumns = [];
    private int _drawableCount;
    private bool _columnGeometryDirty = true;
    private bool _arrangingColumns;
    private bool _syncingColumnBar;
    private ScrollPosition _columnOffset;
    private (int First, int End) _columnViewport;
    private TableSource? _source;
    private TableColumn? _sortColumn;
    private SortDirection _sortDirection;
    private int _sortGeneration;
    private Task? _sortRunning;
    private HandlerList<EventArgs> _sortChanged;

    /// <summary>Creates an empty table.</summary>
    public TableView()
    {
        Composition.Add(_preparedHeaders, CompositionLayer.Content);
        Composition.Add(new HeaderVisual(this), CompositionLayer.Content);
        _horizontal.InternalValueChanged = static bar =>
        {
            if (bar.Parent is TableView { _arrangingColumns: false, _syncingColumnBar: false } table)
            {
                table.SetColumnOffset(bar.Value);
            }
        };
        _horizontal.WheelMovementByOwner = ScrollColumnsBy;
        AddPart(_horizontal, above: true);
    }

    /// <summary>Occurs after the confirmed sort column or direction changes.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the table was disposed.</exception>
    public event UIHandler<EventArgs>? SortChanged
    {
        add
        {
            ThrowIfTerminal();
            _sortChanged.Add(value);
        }

        remove => _sortChanged.Remove(value);
    }

    /// <summary>Gets or sets the rows, or null for none.</summary>
    /// <remarks>A new source ends any edit, clears the selection and scrolls to the top.</remarks>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public TableSource? Items
    {
        get => _source;
        set
        {
            ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
            if (_source != value)
            {
                foreach (var column in _columns)
                {
                    if (column.Binding is { } binding) { VerifyFieldOwner(value, binding.Field); }
                }
                EndEdit();
                ClearHeaderFocus();
                _source = value;
                _sortBeforeSourceChange = null;
                var generation = ++_sortGeneration;
                SourceReplaced();
                if (generation == _sortGeneration) { ResetOrReadPublishedSort(); }
            }
        }
    }

    /// <summary>Gets the columns, in order; set them when constructing the table, or add and remove them later.</summary>
    public IReadOnlyList<TableColumn> Columns
    {
        get => _columns;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var column in value)
            {
                AddColumn(column);
            }
        }
    }

    /// <summary>Gets the column the rows are sorted by, or null.</summary>
    public TableColumn? SortColumn => _sortColumn;

    /// <summary>Gets the direction the rows are sorted in.</summary>
    public SortDirection SortDirection => _sortDirection;

    private protected override ItemSource? Source => _source;

    private protected override float HeaderHeight => _columns.Count > 0 ? _headerHeight : 0;

    private protected override float FooterHeight =>
        _horizontal.Visible ? EffectiveTheme.Metrics.ScrollBarSize : 0;

    private double HorizontalOffset => _horizontal.Visible ? _columnOffset.Value : 0;

    internal bool OwnsHorizontalViewportBar(ScrollBar bar) =>
        ReferenceEquals(_horizontal, bar) && bar.Orientation == Orientation.Horizontal;

    private double MaximumColumnOffset => Math.Max(0, _columnStarts[_columns.Count] - RowArea.Width);

    /// <summary>Adds <paramref name="column"/> as the last column.</summary>
    /// <param name="column">A column of no other table.</param>
    /// <exception cref="InvalidOperationException">The column belongs to a table already.</exception>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public void AddColumn(TableColumn column) => InsertColumn(_columns.Count, column);

    /// <summary>Inserts a column at the specified display position.</summary>
    public void InsertColumn(int index, TableColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        VerifyMutable();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, _columns.Count);
        if (column.Table is not null)
        {
            throw new InvalidOperationException("The column belongs to a table already.");
        }

        if (column.Binding is { } binding) { VerifyField(binding.Field); }

        column.Table = this;
        _columns.Insert(index, column);
        if (UpdateColumnSet()) { NotifySortChanged(); }
        QueueInitialColumnPersonalization();
    }

    /// <summary>Removes <paramref name="column"/>; a sort by it, an edit in it and a press on its header end.</summary>
    /// <param name="column">The column.</param>
    /// <returns>True when the table had it.</returns>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public bool RemoveColumn(TableColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (!_columns.Remove(column))
        {
            return false;
        }

        column.Table = null;
        bool sortChanged = UpdateColumnSet();
        var sortAfterRemoval = (_sortColumn, _sortDirection);
        HeaderColumnLeft(column);
        if (_edit?.Column == column)
        {
            EndEdit();
        }

        if (sortChanged && sortAfterRemoval == (_sortColumn, _sortDirection)) { NotifySortChanged(); }
        return true;
    }

    /// <summary>
    /// Asks the source to sort the rows by <paramref name="column"/>; the old order shows until it completes, and the
    /// selected rows are found again by their keys afterwards.
    /// </summary>
    /// <param name="column">A column of this table.</param>
    /// <param name="direction">The direction.</param>
    /// <returns>A task completing when the rows are in the new order, or the request was replaced by a newer one.</returns>
    /// <exception cref="ArgumentException">The column is not one of this table's.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Not a defined direction.</exception>
    /// <exception cref="NotSupportedException">The source does not support this sort.</exception>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public async ValueTask SortAsync(TableColumn column, SortDirection direction)
    {
        var result = await SortCoreAsync(column, direction);
        if (!result.IsSuccess) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(result.Error); }
    }

    private async ValueTask<Result<Exception>> SortCoreAsync(TableColumn column, SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(column);
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (!Enum.IsDefined(direction))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Not a defined sort direction.");
        }

        if (column.Table != this)
        {
            throw new ArgumentException("The column is not one of this table's.", nameof(column));
        }

        if (_source is not { } source) { return new(new NotSupportedException("This table has no source to sort.")); }
        var bindingAtAdmission = column.Binding;
        var request = new SortRequest(source, column, bindingAtAdmission, column.Membership, ++_sortGeneration,
            bindingAtAdmission is null && source.UsesPositionalColumns ? _columns.IndexOf(column) : -1);
        _positionalSort = request.Position >= 0 ? request : null;
        if (request.Binding is { } binding)
        {
            return await SortBoundColumnAsync(request, binding, direction);
        }

        EndEdit();
        if (!IsCurrentSort(request))
        {
            ReleasePositionalSort(request);
            return default;
        }

        // Requests reach the source in order, one at a time; one still waiting when a newer one arrives never starts.
        var previous = _sortRunning;
        var done = new TaskCompletionSource();
        _sortRunning = done.Task;
        try
        {
            if (previous is { IsCompleted: false })
            {
                await previous;
            }

            if (!IsCurrentSort(request)) { return default; }

            var version = source.OrderVersion;
            try { await source.SortAsync(source.SourceColumn(column, request.Position), direction); }
            catch (NotSupportedException refusal) { return IsCurrentSort(request) ? new(refusal) : default; }
            source.PublishReorderIfUnchanged(version);

            if (IsCurrentSort(request))
            {
                SelectionReordered();
                if (IsCurrentSort(request))
                {
                    SetSort(direction == SortDirection.None ? null : column, direction, request.Position);
                }
            }
        }
        finally
        {
            ReleasePositionalSort(request);
            done.SetResult();
            if (_sortRunning == done.Task)
            {
                _sortRunning = null;
            }
        }
        return default;
    }

    /// <summary>Runs when the sort column or direction changed, before the <see cref="SortChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnSortChanged(EventArgs e) => default;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        EnsureColumnGeometry();
        _horizontal.Visible = WantsHorizontalBar(size, _columnStarts[_columns.Count]);
        _arrangingColumns = true;
        try { base.ArrangeCore(size); }
        finally { _arrangingColumns = false; }
        ArrangeEditor();
    }

    private bool WantsHorizontalBar(SizeF size, double extent) => WantsHorizontalBar(size, extent, ItemCount);

    private bool WantsHorizontalBar(SizeF size, double extent, int count)
    {
        bool vertical = count * (double)RowHeight > size.Height - HeaderHeight;
        return extent > size.Width - (vertical ? EffectiveTheme.Metrics.ScrollBarSize : 0);
    }

    private protected override void ConfigureRowViewport()
    {
        var metrics = EffectiveTheme.Metrics;
        var area = RowArea;
        if (_horizontal.Visible)
        {
            _columnOffset.Clamp(MaximumColumnOffset);
            _horizontal.SetScrollRange((float)Math.Min(float.MaxValue, _columnStarts[_columns.Count]), area.Width,
                (float)_columnOffset.Value, metrics.FieldPadding * 4);
            _horizontal.ArrangeExact(HorizontalBarSlot(area));
        }

        UpdateColumnViewport();
    }

    private RectangleF HorizontalBarSlot(RectangleF area) => new(0, area.Bottom, area.Width, EffectiveTheme.Metrics.ScrollBarSize);

    private protected override void LoadRow(int index, int slot, ItemSource source, bool replacingRow)
    {
        if (source is TableSource table)
        {
            LoadCells(table, index, slot, _drawableColumns, _columnViewport, replacingRow);
        }
    }

    private protected override string ReadCell(TableSource source, int row, int column) =>
        _columns[column].Binding is { } binding ? binding.Field.ReadText(source.GetKey(row))
            : source.GetCell(row, source.SourceColumn(_columns[column], column));

    private protected override string CopyText(int index, ItemSource source)
    {
        if (source is not TableSource table || _columns.Count == 0)
        {
            return source.GetText(index);
        }

        // Section 20: copied rows separate their cells with tabs.
        var cells = new string[_columns.Count];
        for (var column = 0; column < cells.Length; column++)
        {
            cells[column] = ReadCell(table, index, column);
        }

        return string.Join('\t', cells);
    }

    private protected override void PrepareRow(Rows rows, Theme theme, int index, RectangleF row, Color foreground)
    {
        if (ActiveToolboxColumns is { } projection)
        {
            PrepareToolboxCells(projection, rows, theme, index, row, foreground);
            return;
        }
        var slot = CachedSlot(index);
        if (slot < 0)
        {
            return;
        }

        for (var cell = _columnViewport.First; cell < _columnViewport.End; cell++)
        {
            var column = _drawableColumns[cell];
            var width = _columns[column].Width;
            var x = ColumnStart(column);
            AddRowText(rows, theme, CachedCellAt(slot, cell), new RectangleF(x, row.Y, width, row.Height), foreground,
                _columns[column].Alignment);
        }
    }

    private protected override double ScrollColumnsBy(double delta)
    {
        if (!_horizontal.Visible)
        {
            return 0;
        }

        double consumed = _columnOffset.Move(delta, MaximumColumnOffset);
        if (consumed != 0) { PublishColumnOffset(); }
        return consumed;
    }

    /// <summary>Gets or restores the horizontal viewport position in device-independent pixels.</summary>
    public double HorizontalScrollOffset
    {
        get => HorizontalOffset;
        set => SetColumnOffset(double.IsFinite(value) ? value : 0);
    }

    private void SetColumnOffset(double wanted)
    {
        double offset = Math.Clamp(wanted, 0, MaximumColumnOffset);
        if (_columnOffset.SubtractFrom(offset) == 0) { return; }
        _columnOffset.Set(offset, MaximumColumnOffset);
        PublishColumnOffset();
    }

    private void PublishColumnOffset()
    {
        bool wasSyncingBar = _syncingColumnBar;
        _syncingColumnBar = true;
        try { _horizontal.Value = (float)_columnOffset.Value; }
        finally { _syncingColumnBar = wasSyncingBar; }
        UpdateColumnViewport();
        LoadVisibleRows();
        Invalidate(Affects.Paint);
        ArrangeEditor();
    }

    /// <summary>Ends the edit and the sorts, and releases the columns, which may join another table.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        _edit = null;
        _sortGeneration++;
        foreach (var column in _columns)
        {
            column.Table = null;
        }

        _columns.Clear();
        _sortChanged = default;
        return base.ReleaseFrameworkState();
    }

    /// <summary>Gets the text a visible cell paints, from the row cache, or empty when its row is not read.</summary>
    internal string PaintedCell(int row, int column) =>
        CachedSlot(row) is var slot and >= 0 ? CellForColumn(slot, column) : string.Empty;

    private string CellForColumn(int slot, int column) =>
        Array.BinarySearch(_drawableColumns, 0, _drawableCount, column) is var cell and >= 0
            ? CachedCellAt(slot, cell) : string.Empty;

    /// <summary>Repaints after a column's width, alignment or header changed; the cached cells stay.</summary>
    internal void ColumnLayoutChanged()
    {
        _toolboxColumnRevision++;
        _columnGeometryDirty = true;
        Invalidate(Affects.Measure | Affects.Paint);
    }

    internal void VerifyField(TableField field)
    {
        VerifyMutable();
        VerifyFieldOwner(_source, field);
    }

    internal void VerifyColumnMutation() => VerifyMutable();

    internal void ColumnBindingChanged(TableColumn column)
    {
        _toolboxColumnRevision++;
        if (_edit?.Column == column) { EndEdit(); }
        if (_source?.PublishedFieldSort is { } confirmed)
        {
            if (UpdatePublishedSort(confirmed)) { NotifySortChanged(); }
        }
        else if (_sortColumn == column) { SetSort(null, SortDirection.None); }
        ForgetRows();
    }

    private static void VerifyFieldOwner(TableSource? source, TableField field)
    {
        if (source is not null && source.RecordSource != field.Owner)
        {
            throw new ArgumentException("The field belongs to another record source.", nameof(field));
        }
    }

    private bool IsCurrentSort(SortRequest request) =>
        request.Generation == _sortGeneration && !IsDisposingOrDisposed && _source == request.Source &&
        request.Column.Table == this && request.Column.Membership == request.Membership &&
        request.Column.Binding == request.Binding && (request.Position < 0 || IsAtSortPosition(request.Column, request.Position));

    private readonly record struct SortRequest(
        TableSource Source, TableColumn Column, ColumnBinding? Binding, int Membership, int Generation, int Position);

    private void SetSort(TableColumn? column, SortDirection direction, int position = -1)
    {
        if (UpdateSortIndicator(column, direction, position)) { NotifySortChanged(); }
    }

    private bool UpdateSortIndicator(TableColumn? column, SortDirection direction, int position = -1)
    {
        if (_sortColumn == column && _sortDirection == direction) { return false; }

        _sortColumn = column;
        _sortDirection = direction;
        _completedSortPosition = column is null ? -1 : position;
        Invalidate(Affects.Paint);
        return true;
    }

    private void NotifySortChanged() => SetterEvents.Raise(this, static table => table.RaiseSortChangedAsync());

    private ValueTask RaiseSortChangedAsync()
    {
        var hook = OnSortChanged(EventArgs.Empty);
        if (!hook.IsCompletedSuccessfully)
        {
            return RaiseSortChangedAfterAsync(hook);
        }

        _ = hook.AsTask();
        return _sortChanged.RaiseAsync(this, EventArgs.Empty);
    }

    private async ValueTask RaiseSortChangedAfterAsync(ValueTask hook)
    {
        await hook;
        await _sortChanged.RaiseAsync(this, EventArgs.Empty);
    }

    // Where a column starts, scrolling included.
    internal ItemMenuCell? CaptureItemMenuCell(PointF? point)
    {
        int index = point is { } position ? FindHeaderColumn(position.X, includeEnd: false) : FocusedColumn;
        if ((uint)index >= (uint)_columns.Count) { return null; }
        var column = _columns[index];
        return new(column, column.Binding, index, column.Membership, _columnStructure);
    }

    internal RectangleF ContextMenuCellBounds(RectangleF row, ItemMenuCell cell)
    {
        if (row.Width <= 0 || row.Height <= 0) { return RectangleF.Empty; }
        int index = (uint)cell.Index < (uint)_columns.Count && _columns[cell.Index] == cell.Column
            ? cell.Index : _columns.IndexOf(cell.Column);
        return index < 0 ? RectangleF.Empty : RectangleF.Intersect(row,
            RectangleF.FromLTRB(ColumnStart(index), row.Top, (float)HeaderEnd(index), row.Bottom));
    }

    internal bool IsItemMenuCellCurrent(ItemMenuCell cell) =>
        cell.Column.Table == this && cell.Column.Membership == cell.Membership && cell.Column.Binding == cell.Binding &&
        (cell.Binding is not null || _columnStructure == cell.Structure &&
            (uint)cell.Index < (uint)_columns.Count && _columns[cell.Index] == cell.Column);

    internal SettledColumn? ReadSettledColumn(TableColumn column)
    {
        if (_columnGeometryDirty || IsLayoutDirty || !IsVisibleInTree || Surface?.Host is not { Native: not null, IsRetiring: false } ||
            column.Table != this)
        {
            return null;
        }

        int index = _columns.IndexOf(column);
        if (index < 0) { return null; }
        var area = RowArea;
        double left = area.X + RelativeColumnPosition(_columnStarts[index]);
        double right = area.X + RelativeColumnPosition(_columnStarts[index + 1]);
        double visible = Math.Max(0, Math.Min(area.Right, right) - Math.Max(area.Left, left));
        return new(left, column.Width, visible);
    }

    internal readonly record struct SettledColumn(double Left, float Width, double Visible);

    private float ColumnStart(int column)
    {
        EnsureColumnGeometry();
        return RowArea.X + (float)RelativeColumnPosition(_columnStarts[column]);
    }

    private double RelativeColumnPosition(double position) => _horizontal.Visible ? _columnOffset.SubtractFrom(position) : position;

    private void EnsureColumnGeometry()
    {
        if (!_columnGeometryDirty) { return; }
        if (_columnStarts.Length <= _columns.Count) { Array.Resize(ref _columnStarts, _columns.Count + 1); }
        if (_drawableColumns.Length < _columns.Count) { Array.Resize(ref _drawableColumns, _columns.Count); }
        var count = 0;
        var changed = false;
        for (var column = 0; column < _columns.Count; column++)
        {
            var width = _columns[column].Width;
            _columnStarts[column + 1] = _columnStarts[column] + width;
            if (width > 0)
            {
                changed |= count >= _drawableCount || _drawableColumns[count] != column;
                _drawableColumns[count++] = column;
            }
        }

        if (changed || count != _drawableCount) { ForgetCachedRows(); }
        _drawableCount = count;
        _columnGeometryDirty = false;
    }

    private void UpdateColumnViewport()
    {
        EnsureColumnGeometry();
        _columnViewport = ReadColumnViewport(HorizontalOffset, RowArea.Width);
    }

    private (int First, int End) ReadColumnViewport(double left, float width)
    {
        var right = left + width;
        var first = ColumnBoundary(left, start: false);
        return (first, right > left ? ColumnBoundary(right, start: true) : first);
    }

    private int ColumnBoundary(double x, bool start)
    {
        var low = 0;
        var high = _drawableCount;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var column = _drawableColumns[middle];
            var before = start ? _columnStarts[column] < x : _columnStarts[column + 1] <= x;
            if (before) { low = middle + 1; }
            else { high = middle; }
        }

        return low;
    }
}
