using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private IEnumerable<GridToolboxReservation> ReadAuthoredGridReservations(Grid grid)
    {
        if (_document.Relationship(grid, _gridControls)?.Value is not IEnumerable<object> children) { yield break; }
        foreach (var child in children)
        {
            if (child is not Control control || child is not IGridCell cell || !_document.IsIncluded(child) ||
                _document.Find(child) is not { Table: var table }) { continue; }
            if (!control.Visible && cell.Row is int row && cell.Column is int column && GridLayout.RowFits(row, cell.RowSpan))
            {
                yield return new(row, Math.Min(column, grid.Columns - 1), cell.RowSpan, cell.ColumnSpan);
            }

            if (ReadIndex(nameof(IGridCell.Row)) is int authoredRow && ReadIndex(nameof(IGridCell.Column)) is int authoredColumn)
            {
                int rowSpan = ReadIndex(nameof(IGridCell.RowSpan)) ?? 1;
                if (GridLayout.RowFits(authoredRow, rowSpan))
                {
                    int columnSpan = ReadIndex(nameof(IGridCell.ColumnSpan)) ?? 1;
                    yield return new(authoredRow, Math.Min(authoredColumn, grid.Columns - 1), rowSpan, columnSpan);
                }
            }

            int? ReadIndex(string name) => table.Members.FirstOrDefault(member => member.Name == name) is { } entry &&
                _document.Declaration(child, entry)?.Value is int value ? value : null;
        }
    }

    private static bool IsReservedGridSlot(IEnumerable<GridToolboxReservation> reservations, GridToolboxSlot slot) =>
        reservations.Any(reservation => slot.Row >= reservation.Row && slot.Row - reservation.Row < reservation.RowSpan &&
            slot.Column >= reservation.Column && slot.Column - reservation.Column < reservation.ColumnSpan);

    private readonly record struct GridToolboxReservation(int Row, int Column, int RowSpan, int ColumnSpan);
}
