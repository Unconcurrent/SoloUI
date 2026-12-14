namespace SoloUI.Controls;

/// <summary>Declares typed selector columns for a collection table source.</summary>
/// <typeparam name="TRow">The record type inferred from the collection.</typeparam>
public sealed class TableColumns<TRow>
{
    private readonly Dictionary<TableColumn, TableSelector<TRow>> _selectors = [];

    internal TableColumns() { }

    /// <summary>Creates a stock column that displays the selected value.</summary>
    /// <typeparam name="TValue">The value type inferred from the selector.</typeparam>
    /// <param name="header">The column caption.</param>
    /// <param name="select">Gets the value from a record.</param>
    /// <param name="sortable">Whether the column can be sorted.</param>
    /// <param name="comparer">A custom sort order. By default strings sort ordinally and other values use their default comparer.</param>
    /// <returns>A column to include in the collection returned to <see cref="TableSource.FromItems{TRow}"/>.</returns>
    public TableColumn Column<TValue>(string header, Func<TRow, TValue> select, bool sortable = true, IComparer<TValue>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(select);
        var column = new TableColumn(header) { Sortable = sortable };
        _selectors.Add(column, new TableSelector<TRow, TValue>(select, comparer ?? (typeof(TValue) == typeof(string)
            ? (IComparer<TValue>)(object)StringComparer.Ordinal : Comparer<TValue>.Default)));
        return column;
    }

    internal TableSelector<TRow> SelectorOf(TableColumn column) =>
        _selectors.TryGetValue(column, out var selector) && column.Binding is null
            ? selector : throw new ArgumentException("Declare the column with this builder and its selector.", nameof(column));
}

internal abstract class TableSelector<TRow>
{
    internal abstract TableValues Prepare(TableItem<TRow>[] rows);
}

internal sealed class TableSelector<TRow, TValue>(Func<TRow, TValue> select, IComparer<TValue> comparer) : TableSelector<TRow>
{
    internal override TableValues Prepare(TableItem<TRow>[] rows)
    {
        var values = new TValue[rows.Length];
        var text = new string[rows.Length];
        for (int index = 0; index < rows.Length; index++)
        {
            var value = select(rows[index].Value);
            values[index] = value;
            text[index] = value switch
            {
                decimal number => SoloFormat.Number(number),
                double number => SoloFormat.Real(number),
                DateTimeOffset instant => SoloFormat.Timestamp(instant, null, null),
                ISpanFormattable number when value is int or uint or long or ulong or float or short or ushort or byte or sbyte
                    => number.ToString(null, SoloFormat.Numbers(null)),
                _ => value?.ToString() ?? string.Empty,
            };
        }
        return new PreparedValues<TValue>(values, text, comparer);
    }
}

internal abstract class TableValues(string[] text)
{
    internal string Text(int index) => text[index];
    internal abstract int[] Sort(SortDirection direction);
}

internal sealed class PreparedValues<TValue>(TValue[] values, string[] text, IComparer<TValue> comparer) : TableValues(text)
{
    internal override int[] Sort(SortDirection direction)
    {
        var order = new int[values.Length];
        for (int index = 0; index < order.Length; index++) { order[index] = index; }
        bool ascending = direction == SortDirection.Ascending;
        Array.Sort(order, (left, right) =>
        {
            int comparison = ascending ? comparer.Compare(values[left], values[right]) : comparer.Compare(values[right], values[left]);
            return comparison != 0 ? comparison : left.CompareTo(right);
        });
        return order;
    }
}
