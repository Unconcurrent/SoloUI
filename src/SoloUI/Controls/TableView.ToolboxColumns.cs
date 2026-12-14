using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public partial class TableView
{
    private int _toolboxColumnRevision;

    private TableToolboxColumns? ActiveToolboxColumns =>
        Window?.ActiveDesignSurface?.ToolboxColumns is { } candidate && candidate.Owner == this &&
        candidate.SpecimenState == candidate.Specimen.PlacementState &&
        _source == candidate.Basis.Source && !_columnGeometryDirty && candidate.Basis == ReadToolboxBasis() ? candidate : null;

    internal bool CanProjectFirstAutoColumn => GetType() == typeof(TableView) && Size.Height == 0 && _columns.Count == 0 &&
        ItemCount > 0 && TableRecordSource.HasFixedColumnReads(_source) && Composition.Parts.Count == 5 &&
        !_horizontal.Visible && !VerticalBar.Visible;

    internal SizeF MeasureFirstColumn(SizeF available) => MeasureRowViewport(available, _headerHeight);

    internal TableToolboxColumns? ProjectToolboxColumns(int index, TableColumn specimen, TableToolboxColumns? previous,
        DesignMoveGeometry? reflow)
    {
        if (Surface is not { } surface || !CanProjectToolboxColumn(index, specimen, reflow)) { return null; }

        var basis = ReadToolboxBasis();
        float scale = surface.Scale;
        var bounds = reflow?.Bounds(this) ?? basis.Bounds;
        var clip = reflow?.Clip(this) ?? basis.Clip;
        var planned = reflow is null ? ReadToolboxViewport(specimen.Width, scale) : ReadFirstColumnViewport(specimen.Width, bounds, scale);
        if (planned is not { } viewport) { return null; }
        var specimenState = specimen.PlacementState;
        float left = ProjectedColumnLeft(index, index, 0, viewport);
        var header = Rectangle.Intersect(clip, TableDeviceBox(bounds, new(0, 0, viewport.Rows.Width, _headerHeight), scale));
        if (!ToolboxHeaderIntersects(header, bounds, scale, left, specimen.Width)) { return null; }
        if (previous is not null && previous.Owner == this && previous.Index == index && previous.Specimen == specimen &&
            previous.SpecimenState == specimenState && previous.Basis == basis && previous.Reflow == reflow) { return previous; }

        var columns = VisibleToolboxColumns(index, specimen, left, viewport, header.Left - bounds.Left, header.Right - bounds.Left, scale);
        var body = Rectangle.Intersect(clip, TableDeviceBox(bounds, viewport.Rows, scale));
        int firstRow = FirstClippedToolboxRow(viewport.Rows, body, bounds, scale);
        var rows = ReadClippedToolboxRows(columns, basis, viewport.Rows, body.Bottom - bounds.Top, firstRow, scale);
        return rows is not null && specimen.PlacementState == specimenState
            ? new(this, index, specimen, specimenState, basis, columns, firstRow, rows, viewport, reflow) : null;
    }

    private bool CanProjectToolboxColumn(int index, TableColumn specimen, DesignMoveGeometry? reflow) =>
        GetType() == typeof(TableView) && (_columns.Count != 0 || reflow is not null) && !_columnGeometryDirty && !IsLayoutDirty &&
        !IsEditing && specimen.Width > 0 && index >= 0 && index <= _columns.Count &&
        (ItemCount == 0 || TableRecordSource.HasFixedColumnReads(_source)) && !WouldMovePositionalSort(index) && !CapturesTableBar();

    private ToolboxTableViewport? ReadFirstColumnViewport(float width, Rectangle bounds, float scale)
    {
        var size = ToolboxTableTrack.LogicalSize(bounds, scale);
        var rows = new RectangleF(0, _headerHeight, size.Width, MathF.Max(0, size.Height - _headerHeight));
        return width <= rows.Width && ItemCount * (double)RowHeight <= rows.Height
            ? new(rows, null, null, _columnOffset, RowScrollPosition) : null;
    }

    private static Rectangle TableDeviceBox(Rectangle bounds, RectangleF area, float scale) => Rectangle.FromLTRB(
        bounds.X + LayoutRounding.PhysicalEdge(area.Left, scale), bounds.Y + LayoutRounding.PhysicalEdge(area.Top, scale),
        bounds.X + LayoutRounding.PhysicalEdge(area.Right, scale), bounds.Y + LayoutRounding.PhysicalEdge(area.Bottom, scale));

    internal ToolboxTableTrack? ReadToolboxTrack(ScrollBar bar)
    {
        if (CapturesTableBar() || ActiveToolboxColumns is not { Viewport: var viewport }) { return null; }
        return bar == _horizontal ? viewport.Horizontal : bar == VerticalBar ? viewport.Vertical : null;
    }

    private bool CapturesTableBar() => Surface?.Router.Capture is ScrollBar bar && (bar == _horizontal || bar == VerticalBar);

    private protected override RectangleF PaintedRowArea => ActiveToolboxColumns?.Viewport.Rows ?? RowArea;

    private void PaintNewToolboxTracks(in PaintContext context)
    {
        if (ActiveToolboxColumns is not { } projection || CapturesTableBar()) { return; }
        var viewport = projection.Viewport;
        if (!_horizontal.Visible && viewport.Horizontal is { } horizontal) { PaintTrack(context, horizontal); }
        if (!VerticalBar.Visible && viewport.Vertical is { } vertical) { PaintTrack(context, vertical); }

        static void PaintTrack(in PaintContext context, ToolboxTableTrack track)
        {
            track.Bar.PaintToolboxTrack(context, track.Bounds, track.LogicalSize(context.Canvas.Scale), track.Thumb);
        }
    }

    private int FirstClippedToolboxRow(RectangleF area, Rectangle body, Rectangle bounds, float scale)
    {
        if (body.Width <= 0 || body.Height <= 0) { return ItemCount; }
        int low = FirstVisibleRow;
        int high = ItemCount;
        int top = body.Top - bounds.Top;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (LayoutRounding.PhysicalEdge(RowBounds(middle, area).Bottom, scale) <= top) { low = middle + 1; }
            else { high = middle; }
        }
        return low;
    }

    private string[][]? ReadClippedToolboxRows(ToolboxTableColumn[] columns, ToolboxTableBasis basis, RectangleF area, int bottom,
        int firstRow, float scale)
    {
        var rows = new List<string[]>();
        for (int row = firstRow; row < ItemCount && LayoutRounding.PhysicalEdge(RowBounds(row, area).Top, scale) < bottom; row++)
        {
            if (ReadToolboxCells(row, columns, basis) is not { } cells) { return null; }
            rows.Add(cells);
        }
        return rows.ToArray();
    }

    private bool WouldMovePositionalSort(int index) =>
        _completedSortPosition >= index || _positionalSort is { } sort && sort.Position >= index;

    private ToolboxTableViewport? ReadToolboxViewport(float addition, float scale)
    {
        double extent = _columnStarts[_columns.Count] + addition;
        var live = ReadLiveToolboxViewport();
        if (_horizontal.Visible)
        {
            var horizontal = ReadToolboxTrack(_horizontal, _horizontal.PhysicalBounds, extent, live.Rows.Width, live.Column);
            return live with { Horizontal = horizontal };
        }
        var size = LocalBounds.Size;
        if (!WantsHorizontalBar(size, extent)) { return live; }
        if (Size.Width <= 0 || Size.Height <= 0 || !HasExactDesignMoveOrigin) { return null; }
        return ReadCoupledToolboxViewport(extent, size, scale, live);
    }

    private ToolboxTableViewport ReadCoupledToolboxViewport(double extent, SizeF size, float scale, ToolboxTableViewport live)
    {
        double content = ItemCount * (double)RowHeight;
        float height = RowViewportHeight(size.Height, EffectiveTheme.Metrics.ScrollBarSize);
        var rows = new RectangleF(0, HeaderHeight, size.Width, height);
        var verticalOffset = live.Row;
        ToolboxTableTrack? vertical = null;
        if (content > height)
        {
            var bounds = ProjectChildDeviceBounds(VerticalBarSlot(size, height));
            rows.Width = MathF.Max(0, rows.Width - LayoutRounding.LogicalEdge(bounds.Width, scale));
            verticalOffset.Clamp(Math.Max(0, content - height));
            vertical = ReadToolboxTrack(VerticalBar, bounds, content, height, verticalOffset, scale);
        }
        var horizontalOffset = live.Column;
        horizontalOffset.Clamp(Math.Max(0, extent - rows.Width));
        var horizontal = ReadToolboxTrack(_horizontal, ProjectChildDeviceBounds(HorizontalBarSlot(rows)),
            extent, rows.Width, horizontalOffset, scale);
        return new(rows, horizontal, vertical, horizontalOffset, verticalOffset);
    }

    private static ToolboxTableTrack ReadToolboxTrack(ScrollBar bar, Rectangle bounds, double extent, float viewport,
        ScrollPosition offset, float? scale = null)
    {
        SizeF? measured = scale is { } factor ? ToolboxTableTrack.LogicalSize(bounds, factor) : null;
        return new(bar, bounds, bar.ReadRangeThumb((float)Math.Min(float.MaxValue, extent), viewport, (float)offset.Value, measured));
    }

    private ToolboxTableViewport ReadLiveToolboxViewport() =>
        new(RowArea, ReadLiveTrack(_horizontal), ReadLiveTrack(VerticalBar), _columnOffset, RowScrollPosition);

    private static ToolboxTableTrack? ReadLiveTrack(ScrollBar bar) => bar.Visible ? new(bar, bar.PhysicalBounds, bar.ThumbBounds) : null;

    private ToolboxTableBasis ReadToolboxBasis() => new(Attachment, _columnStructure, _toolboxColumnRevision, DesignResizeRequestRevision,
        _source, _source?.ContentVersion ?? 0, PhysicalBounds, WindowFrame.ClipOf(this), ReadLiveToolboxViewport(), EffectiveTheme,
        ToolboxRenderedScroll, FirstVisibleRow, FocusedIndex, FocusedColumn, _sortColumn, _sortDirection);

    private static bool ToolboxHeaderIntersects(Rectangle clip, Rectangle bounds, float scale, float left, float width)
    {
        int pixelsLeft = LayoutRounding.PhysicalEdge(left, scale);
        int pixelsRight = LayoutRounding.PhysicalEdge(left + width, scale);
        return clip.Height > 0 && Math.Max(pixelsLeft, clip.Left - bounds.Left) < Math.Min(pixelsRight, clip.Right - bounds.Left);
    }

    private ToolboxTableColumn[] VisibleToolboxColumns(int index, TableColumn specimen, float insertionLeft, ToolboxTableViewport viewport,
        int clipLeft, int clipRight, float scale)
    {
        var columns = new List<ToolboxTableColumn>();
        int low = 0;
        int high = _drawableCount;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            int ordinal = _drawableColumns[middle];
            float end = ProjectedColumnLeft(ordinal, index, specimen.Width, viewport) + _columns[ordinal].Width;
            if (LayoutRounding.PhysicalEdge(end, scale) <= clipLeft) { low = middle + 1; }
            else { high = middle; }
        }
        for (int slot = low; slot < _drawableCount; slot++)
        {
            int ordinal = _drawableColumns[slot];
            bool shifts = ordinal >= index;
            float left = ProjectedColumnLeft(ordinal, index, specimen.Width, viewport);
            if (LayoutRounding.PhysicalEdge(left, scale) >= clipRight) { break; }
            columns.Add(new(_columns[ordinal], ordinal, shifts ? ordinal + 1 : ordinal, left));
        }
        int insert = columns.FindIndex(cell => cell.Ordinal > index);
        columns.Insert(insert < 0 ? columns.Count : insert, new(specimen, -1, index, insertionLeft));
        return columns.ToArray();
    }

    private float ProjectedColumnLeft(int ordinal, int index, float width, ToolboxTableViewport viewport)
    {
        double position = _columnStarts[ordinal] + (ordinal >= index ? width : 0);
        return RowArea.X + (float)(viewport.Horizontal.HasValue ? viewport.Column.SubtractFrom(position) : position);
    }

    private string[]? ReadToolboxCells(int row, ToolboxTableColumn[] columns, ToolboxTableBasis basis)
    {
        int cached = CachedSlot(row);
        var result = new string[columns.Length];
        for (int cell = 0; cell < columns.Length; cell++)
        {
            var column = columns[cell];
            bool retained = column.Live >= 0 && (column.Column.Binding is not null || column.Live == column.Ordinal);
            int liveSlot = Array.BinarySearch(_drawableColumns, 0, _drawableCount, column.Live);
            var text = retained && cached >= 0 && liveSlot >= _columnViewport.First && liveSlot < _columnViewport.End
                ? CachedCellAt(cached, liveSlot) : ReadProjectedCell(row, column, basis);
            if (text is null || _source != basis.Source) { return null; }
            result[cell] = text;
            if (basis != ReadToolboxBasis() || _columnGeometryDirty || IsLayoutDirty) { return null; }
        }
        return result;
    }

    private string? ReadProjectedCell(int row, ToolboxTableColumn column, ToolboxTableBasis basis)
    {
        if (_source is not { } source) { return string.Empty; }
        if (column.Live >= 0 && column.Column.Binding is { } binding)
        {
            long key = source.GetKey(row);
            return _source == source && basis == ReadToolboxBasis() && !_columnGeometryDirty && !IsLayoutDirty
                ? binding.Field.ReadText(key) : null;
        }
        return column.Ordinal == 0 ? source.GetCell(row, 0) : string.Empty;
    }

    private static void PrepareToolboxCells(TableToolboxColumns projection, Rows rows, Theme theme,
        int index, RectangleF row, Color foreground)
    {
        int relative = index - projection.FirstRow;
        if ((uint)relative >= (uint)projection.Cells.Length) { return; }
        for (int slot = 0; slot < projection.Columns.Length; slot++)
        {
            var column = projection.Columns[slot];
            AddRowText(rows, theme, projection.Cells[relative][slot], new(column.Left, row.Y, column.Column.Width, row.Height),
                foreground, column.Column.Alignment);
        }
    }

    internal bool MatchesToolboxColumn(TableToolboxColumns projection, TableColumn child)
    {
        var basis = projection.Basis;
        if (_source != basis.Source || _columnGeometryDirty || IsLayoutDirty || IsEditing) { return false; }
        var current = ReadToolboxBasis();
        if (projection.Reflow is { } reflow && !reflow.MatchesLiveLayout()) { return false; }
        var retained = current with
        {
            Structure = basis.Structure,
            Revision = basis.Revision,
            Viewport = basis.Viewport,
            Bounds = projection.Reflow is null ? current.Bounds : basis.Bounds,
            Clip = projection.Reflow is null ? current.Clip : basis.Clip,
        };
        if (current.Viewport != projection.Viewport || CapturesTableBar() || retained != basis ||
            current.Structure != unchecked(basis.Structure + 1) || current.Revision != unchecked(basis.Revision + 1)) { return false; }
        for (int slot = 0; slot < projection.Columns.Length; slot++)
        {
            var cell = projection.Columns[slot];
            if (_columns[cell.Ordinal] != (cell.Live < 0 ? child : cell.Column) || ColumnStart(cell.Ordinal) != cell.Left) { return false; }
            for (int row = 0; row < projection.Cells.Length; row++)
            {
                if (PaintedCell(projection.FirstRow + row, cell.Ordinal) != projection.Cells[row][slot]) { return false; }
            }
        }
        return true;
    }
}

internal sealed record TableToolboxColumns(TableView Owner, int Index, TableColumn Specimen,
    (int Header, int Width, int Minimum, int Alignment, int Sortable, ColumnBinding? Binding) SpecimenState,
    ToolboxTableBasis Basis, ToolboxTableColumn[] Columns, int FirstRow, string[][] Cells, ToolboxTableViewport Viewport,
    DesignMoveGeometry? Reflow)
{
    internal RectangleF? Thumb => Viewport.Horizontal?.Thumb;
    internal double ColumnOffset => Viewport.Horizontal.HasValue ? Viewport.Column.Value : 0;
}

internal readonly record struct ToolboxTableViewport(RectangleF Rows, ToolboxTableTrack? Horizontal, ToolboxTableTrack? Vertical,
    ScrollPosition Column, ScrollPosition Row);

internal readonly record struct ToolboxTableTrack(ScrollBar Bar, Rectangle Bounds, RectangleF Thumb)
{
    internal SizeF LogicalSize(float scale) => LogicalSize(Bounds, scale);

    internal static SizeF LogicalSize(Rectangle bounds, float scale) => new(
        LayoutRounding.LogicalEdge(bounds.Width, scale), LayoutRounding.LogicalEdge(bounds.Height, scale));
}

internal readonly record struct ToolboxTableColumn(TableColumn Column, int Live, int Ordinal, float Left);

internal readonly record struct ToolboxTableBasis(int Attachment, int Structure, int Revision, int Placement, TableSource? Source,
    int Content, Rectangle Bounds, Rectangle Clip, ToolboxTableViewport Viewport, Theme Theme, double RowOffset,
    int FirstRow, int FocusedRow, int FocusedColumn, TableColumn? Sorted, SortDirection Direction);
