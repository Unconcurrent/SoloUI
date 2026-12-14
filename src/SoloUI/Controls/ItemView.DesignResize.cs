using System.Drawing;

namespace SoloUI.Controls;

internal readonly record struct ItemResizePaint(ItemView Owner, RectangleF Rows, int Count, int FirstRow,
    double RowOffset, int FirstColumn = 0, int EndColumn = 0, ScrollPosition Column = default,
    TableResizeCells? Prepared = null);

public abstract partial class ItemView
{
    internal ItemResizePaint? ReadResizeViewport(Rectangle bounds, float scale, out ToolboxTableTrack? vertical,
        out ToolboxTableTrack? horizontal)
    {
        vertical = horizontal = null;
        if (!UsesStockDesignerResizeViewport || _loadingRows || _retryRowsPosted ||
            Composition.Parts.Count != (this is TableView ? 5 : 3)) { return null; }
        var size = ToolboxTableTrack.LogicalSize(bounds, scale);
        int count = _settledRowCount;
        var table = this as TableView;
        if (table is { AllowsItemResize: false }) { return null; }
        bool showHorizontal = table?.ResizeNeedsHorizontal(size, count) == true;
        float height = RowViewportHeight(size.Height, showHorizontal ? EffectiveTheme.Metrics.ScrollBarSize : 0);
        var rows = new RectangleF(0, HeaderHeight, size.Width, height);
        double extent = count * (double)RowHeight;
        var offset = _scroll;
        offset.Clamp(Math.Max(0, extent - height));
        if (extent > height)
        {
            var bar = _vertical.ProjectExactChildSlot(VerticalBarSlot(size, height), bounds, scale);
            rows.Width = MathF.Max(0, size.Width - LayoutRounding.LogicalEdge(bar.Width, scale));
            vertical = MakeResizeTrack(_vertical, bar, (float)extent, height, offset, scale);
        }

        double rendered = offset.Pixels(scale) / (double)scale;
        var paint = new ItemResizePaint(this, rows, count, FirstRowAt(rendered, count), rendered);
        if (table is null) { return paint; }
        return table.ReadResizeColumns(paint, showHorizontal, bounds, scale, out horizontal);
    }

    internal bool HasResizeCells(ItemResizePaint paint)
    {
        if (paint.FirstColumn == paint.EndColumn) { return true; }
        for (int row = paint.FirstRow; row < paint.Count; row++)
        {
            if (RowBounds(row, paint.Rows, paint.RowOffset).Top >= paint.Rows.Bottom) { break; }
            int slot = CachedSlot(row);
            if (slot < 0 ||
                _cachedCells[slot]?.Covers(paint.FirstColumn, paint.EndColumn) != true) { return false; }
        }
        return true;
    }

    private protected bool TryCachedResizeCell(int row, int column, out string text)
    {
        int slot = CachedSlot(row);
        if (slot >= 0 && _cachedCells[slot]?.Covers(column, column + 1) == true)
        {
            text = CachedCellAt(slot, column);
            return true;
        }
        text = string.Empty;
        return false;
    }

    private protected int ResizeRowBoundary(ItemResizePaint paint, int edge, float scale, bool start)
    {
        int low = paint.FirstRow;
        int high = paint.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            var row = RowBounds(middle, paint.Rows, paint.RowOffset);
            bool before = start ? LayoutRounding.PhysicalEdge(row.Bottom, scale) <= edge
                : LayoutRounding.PhysicalEdge(row.Top, scale) < edge;
            if (before) { low = middle + 1; }
            else { high = middle; }
        }
        return low;
    }

    private protected static ToolboxTableTrack MakeResizeTrack(ScrollBar bar, Rectangle bounds, float extent, float viewport,
        ScrollPosition offset, float scale) =>
        new(bar, bounds, bar.ReadRangeThumb(extent, viewport, (float)offset.Value, ToolboxTableTrack.LogicalSize(bounds, scale)));

    internal ScrollBar ResizeVerticalBar => _vertical;
}
