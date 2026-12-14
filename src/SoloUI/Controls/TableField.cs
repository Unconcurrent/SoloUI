namespace SoloUI.Controls;

/// <summary>A stable field owned by the source that stores its records.</summary>
public abstract class TableField
{
    private protected TableField(TableRecordSource owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Owner = owner;
    }

    /// <summary>Gets the field's shared record owner.</summary>
    public TableRecordSource Owner { get; }

    internal abstract string ReadText(long key);
}

/// <summary>A source-owned field with typed value access, formatting and optional saving.</summary>
/// <typeparam name="T">The field value type.</typeparam>
public sealed class TableField<T> : TableField
{
    private readonly Func<long, T> _read;
    private readonly Func<T, string> _format;
    private readonly Func<long, T, CancellationToken, ValueTask<Result<Exception>>>? _save;

    /// <summary>Creates a field for the given record owner.</summary>
    /// <param name="owner">The source that owns the records and changes.</param>
    /// <param name="read">Reads an available value by record key without starting I/O.</param>
    /// <param name="format">Formats a value for a painted cell.</param>
    /// <param name="save">Saves an accepted typed value by key, or null for a read-only field.</param>
    public TableField(TableRecordSource owner, Func<long, T> read, Func<T, string> format,
        Func<long, T, CancellationToken, ValueTask<Result<Exception>>>? save = null) : base(owner)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(format);
        _read = read;
        _format = format;
        _save = save;
    }

    /// <summary>Gets whether the record source can save values for this field.</summary>
    public bool CanSave => _save is not null;

    /// <summary>Reads the available value belonging to <paramref name="recordKey"/>.</summary>
    public T Read(long recordKey) => _read(recordKey);

    /// <summary>Formats a typed <paramref name="value"/> for display.</summary>
    public string Format(T value) => _format(value);

    /// <summary>Saves to the captured record and publishes successful changes to the owner's views.</summary>
    public async ValueTask<Result<Exception>> SaveAsync(long recordKey, T value, CancellationToken cancellationToken = default)
    {
        if (_save is null) { return new(new NotSupportedException("The field is read-only.")); }
        if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        var saved = await _save(recordKey, value, cancellationToken);
        if (saved.IsSuccess) { Owner.PublishRecordChanged(recordKey); }
        return saved;
    }

    internal override string ReadText(long key) => Format(Read(key));
}
