namespace SoloUI.Controls;

/// <content>The owned columns, table settings and sort notification.</content>
public partial class TableView
{
    /// <summary>Gets the table's own design declarations.</summary>
    public static new DesignTable<TableView> DesignInfo { get; } = DesignTable.Extend<TableView>(
            ItemView.DesignInfo, static () => new TableView())
        .Collection<TableColumn>(nameof(Columns), static table => table.Columns,
            static (table, index, column) => table.InsertColumn(index, column),
            static (table, index) => table.RemoveColumn(table.Columns[index]))
        .CodeOnly(nameof(HorizontalScrollOffset), "The viewport follows live content and navigation.")
        .CodeOnly(nameof(PersonalizationKey), "Application code assigns a stable table identity within a window scope.")
        .CodeOnly(nameof(PersistPersonalization), "Application code chooses whether to retain edited widths.")
        .CodeOnly(nameof(Items), "The application supplies each independent ordered binding.")
        .CodeOnly(nameof(FocusedColumn), "The focused column follows selection and keyboard navigation.")
        .Event<EventArgs>(nameof(SortChanged), static (table, handler) => table.SortChanged += handler,
            static (table, handler) => table.SortChanged -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;
}
