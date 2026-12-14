using System.Drawing;

namespace SoloUI.Controls;

public partial class TableView
{
    private const int _maximumResizeCells = 2048;

    internal TableResizeCells? PrepareResizeCells(ItemResizePaint paint, Rectangle bounds, Rectangle clip, float scale,
        TableResizeCells? previous)
    {
        if (_source is not { } source || !TableRecordSource.HasFixedColumnReads(source) || !ResizeLayoutIsSettled()) { return null; }
        var basis = ReadResizeCellBasis(source);
        var band = ReadResizeCellBand(paint, bounds, clip, scale);
        if (previous is { } retained && retained.Basis == basis && retained.Band == band) { return retained; }
        long count = (long)(band.EndRow - band.FirstRow) * band.Width;
        if (count > _maximumResizeCells) { return null; }

        var cells = new string[count];
        if (count == 0) { return new(basis, band, cells); }
        try
        {
            return ReadResizeCells(basis, band, cells) ? new(basis, band, cells) : null;
        }
        catch (Exception exception) when (exception is not ResourceUnavailableException { IsFrameworkFailure: true })
        {
            Surface?.Host?.Application.Boundary.ReportCaught(exception);
            return null;
        }
    }

    private bool ReadResizeCells(TableResizeCellBasis basis, TableResizeCellBand band, string[] cells)
    {
        int at = 0;
        for (int row = band.FirstRow; row < band.EndRow; row++)
        {
            long? key = null;
            for (int cell = band.FirstColumn; cell < band.EndColumn; cell++)
            {
                if (TryCachedResizeCell(row, cell, out var text))
                {
                    cells[at++] = text;
                    continue;
                }
                int ordinal = _drawableColumns[cell];
                var field = _columns[ordinal].Binding?.Field;
                if (field is null && ordinal != 0)
                {
                    cells[at++] = string.Empty;
                    continue;
                }
                if (key is null)
                {
                    key = basis.Source.GetKey(row);
                    if (!ResizeCellBasisIsCurrent(basis)) { return false; }
                }
                cells[at++] = field is null
                    ? basis.Source.RecordSource?.ReadAvailableResizeText(key.Value) ?? string.Empty
                    : field.ReadText(key.Value);
                if (!ResizeCellBasisIsCurrent(basis)) { return false; }
            }
        }
        return true;
    }

    private TableResizeCellBand ReadResizeCellBand(ItemResizePaint paint, Rectangle bounds, Rectangle clip, float scale)
    {
        var body = Rectangle.Intersect(clip, TableDeviceBox(bounds, paint.Rows, scale));
        if (body.Width <= 0 || body.Height <= 0) { return default; }
        int firstRow = ResizeRowBoundary(paint, body.Top - bounds.Top, scale, start: true);
        int endRow = ResizeRowBoundary(paint, body.Bottom - bounds.Top, scale, start: false);
        // Column rectangles are snapped separately. Include the logical interval feeding the two clipped device edges.
        double left = paint.Column.Value + ((body.Left - bounds.Left - 0.5) / scale);
        double right = paint.Column.Value + ((body.Right - bounds.Left + 0.5) / scale);
        int first = Math.Max(paint.FirstColumn, ColumnBoundary(left, start: false));
        int end = Math.Min(paint.EndColumn, ColumnBoundary(right, start: true));
        return new(firstRow, Math.Max(firstRow, endRow), first, Math.Max(first, end));
    }

    private TableResizeCellBasis ReadResizeCellBasis(TableSource source) => new(source, SourceRevision, source.OrderVersion,
        source.ContentVersion, Attachment, ParentRevision, DesignResizeRequestRevision, _columnStructure, _toolboxColumnRevision,
        ReadLiveToolboxViewport(), PhysicalBounds, WindowFrame.ClipOf(this), EffectiveTheme, Surface?.Scale ?? 1,
        DesignMoveLayoutInputRevision, ReadCellResizeBasis());

    private bool ResizeCellBasisIsCurrent(TableResizeCellBasis basis) =>
        ReferenceEquals(_source, basis.Source) && ResizeLayoutIsSettled() && ReadResizeCellBasis(basis.Source) == basis;

    private bool ResizeLayoutIsSettled()
    {
        if (!AllowsItemResize) { return false; }
        for (Control? current = this; current is not null; current = current.Parent)
        {
            if (current.IsLayoutDirty || current.IsDisposingOrDisposed) { return false; }
        }
        return true;
    }
}

internal readonly record struct TableResizeCellBasis(TableSource Source, int SourceRevision, int Order, int Content,
    int Attachment, int Parent, int Placement, int Columns, int ColumnRevision,
    ToolboxTableViewport Live, Rectangle Bounds, Rectangle Clip, Theme Theme, float Scale, int Layout, TableCellResizeBasis? Editor);

internal readonly record struct TableResizeCellBand(int FirstRow, int EndRow, int FirstColumn, int EndColumn)
{
    internal int Width => EndColumn - FirstColumn;
}

internal sealed record TableResizeCells(TableResizeCellBasis Basis, TableResizeCellBand Band, string[] Text)
{
    internal string Read(int row, int column) => Text[((row - Band.FirstRow) * Band.Width) + column - Band.FirstColumn];
}
