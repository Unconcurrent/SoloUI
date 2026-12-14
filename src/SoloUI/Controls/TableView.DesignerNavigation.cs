using System.Drawing;

namespace SoloUI.Controls;

public partial class TableView
{
    internal TableColumn? ReadDesignHeader(PointF point, bool forSort)
    {
        if (!IsInHeader(point) || EdgeAt(point.X) is not null) { return null; }
        if (forSort) { return SortableAt(point.X); }
        int index = FindHeaderColumn(point.X, includeEnd: false);
        return index >= 0 ? _columns[index] : null;
    }

    internal HeaderNavigation ReadHeaderNavigation(TableColumn column) =>
        new(_source, column.Binding, _sortGeneration, column.Binding is null ? _columnStructure : 0);

    internal RectangleF DesignHeaderBounds(TableColumn column)
    {
        int index = _columns.IndexOf(column);
        if (index < 0) { return RectangleF.Empty; }
        EnsureColumnGeometry();
        return RectangleF.Intersect(HeaderBounds(index, 0), new(RowArea.Left, 0, RowArea.Width, LocalBounds.Height));
    }

    internal ValueTask SortHeader(TableColumn column) =>
        SortFromHeaderAsync(column, ReferenceEquals(column, _sortColumn) && _sortDirection == SortDirection.Ascending
            ? SortDirection.Descending : SortDirection.Ascending);

    internal readonly record struct HeaderNavigation(TableSource? Source, ColumnBinding? Binding, int Generation, int PositionalStructure);
}
