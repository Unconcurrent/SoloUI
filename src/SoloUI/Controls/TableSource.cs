namespace SoloUI.Controls;

/// <summary>The direction a table column is sorted in.</summary>
public enum SortDirection
{
    /// <summary>Not sorted.</summary>
    None,

    /// <summary>Smallest first.</summary>
    Ascending,

    /// <summary>Largest first.</summary>
    Descending,
}

/// <summary>
/// The indexed rows of a <see cref="TableView"/> (section 20): an <see cref="ItemSource"/> whose items have cells. Sorting
/// and saving a cell are the source's work and asynchronous, as a database source queries and writes.
/// </summary>
public abstract class TableSource : ItemSource
{
    /// <summary>Creates a read-only table binding over an in-memory collection.</summary>
    /// <typeparam name="TRow">The type of record.</typeparam>
    /// <param name="items">The records to snapshot in their enumeration order.</param>
    /// <param name="columns">Declares the displayed columns using typed selectors.</param>
    /// <param name="key">An optional unique stable key, for records that remain the same item after their values change.</param>
    /// <returns>A source for <see cref="TableView.Items"/> with its matching columns.</returns>
    public static TableItems<TRow> FromItems<TRow>(IEnumerable<TRow> items,
        Func<TableColumns<TRow>, IReadOnlyList<TableColumn>> columns, Func<TRow, long>? key = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(columns);
        var builder = new TableColumns<TRow>();
        return new TableItems<TRow>(items, builder, columns(builder), key);
    }

    internal virtual bool UsesPositionalColumns => true;

    internal virtual int SourceColumn(TableColumn column, int position) => position;

    internal virtual ConfirmedFieldSort? PublishedFieldSort => null;

    /// <summary>Gets the shared record owner for typed fields, or null for a positional source.</summary>
    public virtual TableRecordSource? RecordSource => null;

    /// <summary>Sorts this binding using a source-owned field and returns the actual outcome.</summary>
    public virtual ValueTask<Result<Exception>> SortAsync(
        TableField field, SortDirection direction, CancellationToken cancellationToken = default) =>
        new(new Result<Exception>(new NotSupportedException("This binding does not support field-based sorting.")));

    internal virtual ValueTask<Result<Exception>> SortFromHeaderAsync(TableField field, SortDirection direction, object origin) =>
        SortAsync(field, direction);

    /// <summary>Requests a new available membership and order for this binding alone.</summary>
    /// <param name="query">Proposes records from the same owner from the current fixed order.</param>
    /// <param name="cancellationToken">Cancels publication of this query.</param>
    /// <remarks>
    /// A successful general query does not confirm a column sort, even when it retains some records.
    /// Prepare a large fixed result with <see cref="IItemOrderSnapshot.Prepare"/> before returning it to avoid
    /// an index scan at publication.
    /// </remarks>
    /// <returns>The outcome of the query and publication. The current order remains usable while it is pending.</returns>
    public virtual ValueTask<Result<Exception>> QueryOrderAsync(
        Func<IItemOrderSnapshot, CancellationToken, ValueTask<Result<IItemOrderSnapshot, Exception>>> query,
        CancellationToken cancellationToken = default) =>
        new(new Result<Exception>(new NotSupportedException("This binding does not support ordered record queries.")));

    /// <summary>Gets the text of the cell at <paramref name="row"/> and <paramref name="column"/>.</summary>
    /// <param name="row">The row's position.</param>
    /// <param name="column">The column's position in the table's columns.</param>
    /// <returns>The text; never null.</returns>
    public abstract string GetCell(int row, int column);

    /// <inheritdoc/>
    /// <remarks>A row's text, as type-ahead searches it, is its first cell.</remarks>
    public override string GetText(int index) => GetCell(index, 0);

    /// <summary>
    /// Sorts the rows by <paramref name="column"/>, then reports the new order with a reset; the old order shows until it
    /// completes. The default implementation reports <see cref="NotSupportedException"/>.
    /// </summary>
    /// <param name="column">The column's position.</param>
    /// <param name="direction">The direction.</param>
    /// <returns>A task completing when the rows are in the new order.</returns>
    public virtual ValueTask SortAsync(int column, SortDirection direction) =>
        ValueTask.FromException(new NotSupportedException("This table source does not support positional sorting."));

    /// <summary>
    /// Saves <paramref name="text"/> as the cell's new content; the editor stays open and busy until it completes, and a
    /// failure shows as the editor's error. By default cells cannot be changed.
    /// </summary>
    /// <param name="row">The row's position.</param>
    /// <param name="column">The column's position.</param>
    /// <param name="text">The text the user entered.</param>
    /// <returns>Success, or the failure whose message the editor shows.</returns>
    public virtual ValueTask<Result<Exception>> SetCellAsync(int row, int column, string text) =>
        new(new Result<Exception>(new NotSupportedException("The cells of this table cannot be changed.")));
}

internal readonly record struct ConfirmedFieldSort(TableField? Field, SortDirection Direction, object? Origin);

/// <summary>One column of a <see cref="TableView"/>.</summary>
public sealed partial class TableColumn
{
    internal const float DefaultWidth = 120;

    private Drawing.Icon? _headerIcon;

    /// <summary>Gets or sets an optional icon before the header text, independent of its sort indicator.</summary>
    public Drawing.Icon? HeaderIcon
    {
        get => _headerIcon;
        set
        {
            Table?.VerifyColumnMutation();
            _headerIcon = value;
            Table?.ColumnLayoutChanged();
        }
    }

    private string? _header;
    private float? _width;
    private float? _minimumWidth;
    private Alignment? _alignment;
    private bool? _sortable;
    private TableView? _table;
    private int _widthRevision;
    private int _minimumWidthRevision;
    private int _alignmentRevision;
    private int _sortableRevision;
    private int _headerRevision;

    /// <summary>Creates a column with the default header and width.</summary>
    public TableColumn() { }

    /// <summary>Creates a column.</summary>
    /// <param name="header">The header text.</param>
    public TableColumn(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        _header = header;
    }

    /// <summary>Gets or sets the header text.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public string Header
    {
        get => _header ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Table?.VerifyColumnMutation();
            if (_header != value) { _headerRevision++; }
            _header = value;
            Table?.ColumnLayoutChanged();
            NotifyHeaderChanged();
        }
    }

    private void NotifyHeaderChanged() => Table?.Window?.ActiveDesignSurface?.HostedTextChanged?.Invoke(this);

    /// <summary>Gets or sets the width in logical units, at least <see cref="MinimumWidth"/>. 120 by default.</summary>
    public float Width
    {
        get => MathF.Max(MinimumWidth, _width ?? DefaultWidth);
        set
        {
            Table?.VerifyColumnMutation();
            Store(ref _width, float.IsFinite(value) ? value : MinimumWidth, ref _widthRevision);
            Table?.ColumnLayoutChanged();
        }
    }

    /// <summary>Gets or sets the smallest width resizing allows. 24 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Negative or not finite.</exception>
    public float MinimumWidth
    {
        get => _minimumWidth ?? 24;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Table?.VerifyColumnMutation();
            if (!float.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            Store(ref _minimumWidth, value, ref _minimumWidthRevision);
            Table?.ColumnLayoutChanged();
        }
    }

    /// <summary>Gets or sets how cells align their text; numbers are usually <see cref="Alignment.End"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Stretch or not a defined value.</exception>
    public Alignment Alignment
    {
        get => _alignment ?? Alignment.Start;
        set
        {
            if (value is not (Alignment.Start or Alignment.Center or Alignment.End))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Cells align Start, Center or End.");
            }

            Table?.VerifyColumnMutation();
            Store(ref _alignment, value, ref _alignmentRevision);
            Table?.ColumnLayoutChanged();
        }
    }

    /// <summary>Gets or sets whether clicking the header sorts by the column. True by default.</summary>
    public bool Sortable
    {
        get => _sortable ?? true;
        set => SetSortable(value);
    }

    private void SetSortable(bool? value)
    {
        Table?.VerifyColumnMutation();
        bool previous = Sortable;
        bool declarationChanged = _sortable != value;
        Store(ref _sortable, value, ref _sortableRevision);
        if (previous != Sortable) { Table?.ColumnSortabilityChanged(this); }
        else if (declarationChanged) { Table?.Window?.ActiveDesignSurface?.ColumnSortabilityDeclarationChanged?.Invoke(this); }
    }

    /// <summary>Binds this column to a stable field and optionally supplies its typed editor.</summary>
    /// <typeparam name="T">The source field's value type.</typeparam>
    /// <param name="field">The field owned by the table's shared record source.</param>
    /// <param name="editorFactory">Creates an editor for a captured key, field and value, or declines by returning null.</param>
    /// <returns>This column.</returns>
    public TableColumn Bind<T>(TableField<T> field, Func<long, TableField<T>, T, CellEditorBinding<T>?>? editorFactory = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        Table?.VerifyField(field);
        Binding = new BoundField<T>(field, editorFactory);
        Table?.ColumnBindingChanged(this);
        return this;
    }

    internal ColumnBinding? Binding { get; private set; }

    internal (int Header, int Width, int Minimum, int Alignment, int Sortable, ColumnBinding? Binding) PlacementState =>
        (_headerRevision, _widthRevision, _minimumWidthRevision, _alignmentRevision, _sortableRevision, Binding);

    internal int Membership { get; private set; }
    internal TableView? Table
    {
        get => _table;
        set
        {
            _table = value;
            Membership++;
        }
    }
}

internal abstract class ColumnBinding
{
    internal abstract TableField Field { get; }

    internal abstract TypedCellDraft? CreateDraft(long key);
}

internal sealed class BoundField<T>(TableField<T> valueField, Func<long, TableField<T>, T, CellEditorBinding<T>?>? editorFactory)
    : ColumnBinding
{
    internal override TableField Field => valueField;

    internal override TypedCellDraft? CreateDraft(long key)
    {
        if (editorFactory is null || !valueField.CanSave) { return null; }
        var value = valueField.Read(key);
        var binding = editorFactory(key, valueField, value);
        if (binding is null) { return null; }
        if (binding.Control.Parent is not null || binding.Control.Surface is not null || binding.Control.IsDisposingOrDisposed)
        {
            throw new InvalidOperationException("A cell editor factory must return an unowned, live control.");
        }
        binding.Editor.Value = value;
        return new TypedCellDraft<T>(key, valueField, binding);
    }
}
