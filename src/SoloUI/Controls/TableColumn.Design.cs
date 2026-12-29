namespace SoloUI.Controls;

/// <content>The column's declared geometry and presentation settings.</content>
public sealed partial class TableColumn
{
    /// <summary>Gets the model's own design declarations.</summary>
    public static DesignTable<TableColumn> DesignInfo { get; } = DesignTable.Extend<TableColumn>(null, static () => new TableColumn())
        .Value(nameof(Header), static column => column.Header, static (column, value) => column.Header = value,
            static (TableColumn column, out string value) => (value = column.Header) == column._header,
            static column => column.ResetHeader(), CodeWriters.StringLiteral)
        .Value(nameof(HeaderIcon), static column => column.HeaderIcon, static (column, value) => column.HeaderIcon = value,
            static (TableColumn column, out Drawing.Icon? value) => (value = column.HeaderIcon) != null,
            static column => column.HeaderIcon = null, CodeWriters.WriteIcon)
        .Value(nameof(Width), static column => column.Width, static (column, value) => column.Width = value,
            static (TableColumn column, out float value) => (value = column._width.GetValueOrDefault()) == column._width,
            static column => column.ResetWidth(), CodeWriters.Number)
        .Value(nameof(MinimumWidth), static column => column.MinimumWidth, static (column, value) => column.MinimumWidth = value,
            static (TableColumn column, out float value) => (value = column.MinimumWidth) == column._minimumWidth,
            static column => column.ResetMinimumWidth(), CodeWriters.Number)
        .Value(nameof(Alignment), static column => column.Alignment, static (column, value) => column.Alignment = value,
            static (TableColumn column, out Alignment value) => (value = column.Alignment) == column._alignment,
            static column => column.ResetAlignment(), static (_, value) => $"global::SoloUI.Alignment.{value}")
        .Value(nameof(Sortable), static column => column.Sortable, static (column, value) => column.Sortable = value,
            static (TableColumn column, out bool value) => (value = column.Sortable) == column._sortable,
            static column => column.ResetSortable(), CodeWriters.Boolean)
        .CodeOnly(nameof(PersonalizationKey), "Application code assigns stable column identities.")
        .Build();

    /// <summary>Gets the design metadata for this column.</summary>
    public DesignTable Design { get; } = DesignInfo;

    /// <summary>Clears the declared header.</summary>
    public void ResetHeader()
    {
        Table?.VerifyColumnMutation();
        if (_header is not null) { _headerRevision++; }
        _header = null;
        Table?.ColumnLayoutChanged();
        NotifyHeaderChanged();
    }

    /// <summary>Clears the declared width.</summary>
    public void ResetWidth() => Reset(ref _width, ref _widthRevision);

    /// <summary>Clears the declared minimum width.</summary>
    public void ResetMinimumWidth() => Reset(ref _minimumWidth, ref _minimumWidthRevision);

    /// <summary>Clears the declared alignment.</summary>
    public void ResetAlignment() => Reset(ref _alignment, ref _alignmentRevision);

    /// <summary>Clears the declared sort eligibility.</summary>
    public void ResetSortable() => SetSortable(null);

    private void Reset<T>(ref T? declaration, ref int revision) where T : struct
    {
        Table?.VerifyColumnMutation();
        Store(ref declaration, null, ref revision);
        Table?.ColumnLayoutChanged();
    }

    private static void Store<T>(ref T? declaration, T? value, ref int revision) where T : struct
    {
        if (!Nullable.Equals(declaration, value)) { revision++; }
        declaration = value;
    }

    internal int Revision(ColumnSetting setting) => setting switch
    {
        ColumnSetting.Width => _widthRevision,
        ColumnSetting.MinimumWidth => _minimumWidthRevision,
        ColumnSetting.Alignment => _alignmentRevision,
        ColumnSetting.Sortable => _sortableRevision,
        _ => throw new ArgumentOutOfRangeException(nameof(setting)),
    };
}

internal enum ColumnSetting { Width, MinimumWidth, Alignment, Sortable }
