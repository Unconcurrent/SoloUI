using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Controls;

/// <summary>The placement and track sizing of a <see cref="Grid"/>, with working lists reused between layouts.</summary>
internal sealed class GridLayout
{
    private readonly List<GridSlot> _slots = [];
    private List<Control>? _unplaced;
    private readonly List<bool[]> _occupied = [];
    private float[] _columns = [];
    private float[] _rows = [];
    private int _columnCount;
    private int _rowCount;
    private int _occupiedRows;
    private int _occupiedColumns;

    internal bool ResponsiveChildren { get; private set; }

    /// <summary>
    /// Drops the children from the placement cache once a layout pass ends, keeping only the geometry separators paint
    /// from, so removed or disposed children are never retained by the cache.
    /// </summary>
    public void ForgetControls()
    {
        _unplaced?.Clear();
        for (var index = 0; index < _slots.Count; index++)
        {
            _slots[index] = _slots[index] with { Control = null };
        }
    }

    /// <summary>Drops every cached placement, as the grid's disposal requires.</summary>
    public void Release()
    {
        _slots.Clear();
        _unplaced?.Clear();
        _occupied.Clear();
        _occupiedRows = 0;
        _occupiedColumns = 0;
    }

    /// <summary>Gets the placed visible children.</summary>
    public List<GridSlot> Slots => _slots;
    internal ReadOnlySpan<Control> Unplaced => CollectionsMarshal.AsSpan(_unplaced);

    /// <summary>Gets the column widths of the last sizing.</summary>
    public ReadOnlySpan<float> Columns => _columns.AsSpan(0, _columnCount);

    /// <summary>Gets the row heights of the last sizing.</summary>
    public ReadOnlySpan<float> Rows => _rows.AsSpan(0, _rowCount);

    /// <summary>
    /// Places the visible children per section 12. A fixed placement never moves, and layout never throws inside a frame:
    /// cells with both Row and Column go there first, possibly overlapping; cells with only Row then take the first column
    /// of that row where their span fits, else column 0 of that row, overlapping; the rest go in child order, cells with
    /// only Column taking the first row where they fit, adding rows, and the others flowing row by row around taken cells.
    /// </summary>
    public void Place(ReadOnlySpan<Control> children, int columns)
    {
        // Row storage is kept between layouts and cleared in place, so repeated layout allocates nothing once warm.
        _slots.Clear();
        _unplaced?.Clear();
        if (_occupiedColumns != columns)
        {
            // Rows of another width cannot be reused; the row count restarts with them.
            _occupied.Clear();
            _occupiedRows = 0;
            _occupiedColumns = columns;
        }

        for (var row = 0; row < _occupiedRows; row++)
        {
            Array.Clear(_occupied[row]);
        }

        _occupiedRows = 0;
        foreach (var child in children)
        {
            if (child.Visible && child is IGridCell { Row: { } row, Column: { } column } cell)
            {
                if (RowFits(row, cell.RowSpan)) { Add(child, row, Math.Min(column, columns - 1), cell, columns); }
                else { MarkUnplaced(child); }
            }
        }

        foreach (var child in children)
        {
            if (child.Visible && child is IGridCell { Row: { } row, Column: null } cell)
            {
                if (RowFits(row, cell.RowSpan)) { PlaceInRow(child, cell, row, columns); }
                else { MarkUnplaced(child); }
            }
        }

        long cursor = 0;
        foreach (var child in children)
        {
            if (!child.Visible || child is IGridCell { Row: not null })
            {
                continue;
            }

            var cell = child as IGridCell;
            bool placed = cell?.Column is { } fixedColumn
                ? TryPlaceInColumn(child, cell, Math.Min(fixedColumn, columns - 1), columns)
                : TryPlaceFlowing(child, cell, columns, ref cursor);
            if (!placed) { MarkUnplaced(child); }
        }
    }

    private void PlaceInRow(Control child, IGridCell cell, int row, int columns)
    {
        var span = Math.Min(cell.ColumnSpan, columns);
        var last = columns - span;
        var column = 0;
        while (column <= last && !Free(row, column, span, cell.RowSpan)) { column++; }
        // A full fixed row overlaps at column zero rather than leaving its row.
        Add(child, row, column <= last ? column : 0, cell, columns);
    }

    private bool TryPlaceInColumn(Control child, IGridCell cell, int column, int columns)
    {
        var span = Math.Min(cell.ColumnSpan, columns - column);
        for (int row = 0; RowFits(row, cell.RowSpan); row++)
        {
            if (Free(row, column, span, cell.RowSpan))
            {
                Add(child, row, column, cell, columns);
                return true;
            }
        }
        return false;
    }

    private bool TryPlaceFlowing(Control child, IGridCell? cell, int columns, ref long cursor)
    {
        var span = Math.Min(cell?.ColumnSpan ?? 1, columns);
        var rowSpan = cell?.RowSpan ?? 1;
        for (long position = cursor; ; position++)
        {
            long row = position / columns;
            if (!RowFits(row, rowSpan)) { return false; }
            int column = (int)(position % columns);
            if (column <= columns - span && Free((int)row, column, span, rowSpan))
            {
                Add(child, (int)row, column, cell, columns);
                cursor = position + span;
                return true;
            }
        }
    }

    internal static bool RowFits(long row, int span) => row >= 0 && span > 0 && row <= (long)int.MaxValue - span;

    internal bool IsVacant(int row, int column) => !_occupied[row][column];

    private void MarkUnplaced(Control child) => (_unplaced ??= []).Add(child);

    /// <summary>
    /// Gets whether a separator may cross the boundary between tracks <paramref name="index"/> minus 1 and
    /// <paramref name="index"/> within the cross track <paramref name="cross"/>: not when a cell spans across it there.
    /// </summary>
    /// <param name="index">The boundary, from 1, between two columns for a vertical line or two rows for a horizontal one.</param>
    /// <param name="cross">The row a vertical line passes through, or the column a horizontal line passes through.</param>
    /// <param name="vertical">Whether the line is vertical.</param>
    public bool IsOpen(int index, int cross, bool vertical)
    {
        foreach (var slot in _slots)
        {
            var (start, span, crossStart, crossSpan) = vertical
                ? (slot.Column, slot.ColumnSpan, slot.Row, slot.RowSpan)
                : (slot.Row, slot.RowSpan, slot.Column, slot.ColumnSpan);
            if (start < index && index < start + span && crossStart <= cross && cross < crossStart + crossSpan)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Sizes the tracks for <paramref name="available"/> content room; returns the content size with gaps.</summary>
    public SizeF Size(
        IReadOnlyList<GridLength> widths, IReadOnlyList<GridLength> heights, int columns, SizeF available, float gap, float outer,
        float left, GridLayout? settled = null, Func<Control, SizeF, SizeF>? project = null, ProjectHeight? projectHeight = null)
    {
        var rowCount = 0;
        foreach (var slot in _slots)
        {
            rowCount = Math.Max(rowCount, checked(slot.Row + slot.RowSpan));
        }

        Ensure(ref _columns, columns);
        Ensure(ref _rows, rowCount);
        _columnCount = columns;
        _rowCount = rowCount;
        var columnTracks = _columns.AsSpan(0, columns);
        var rowTracks = _rows.AsSpan(0, rowCount);
        var room = new SizeF(
            available.Width - (gap * (columns - 1)) - (2 * outer), available.Height - (gap * Math.Max(0, rowCount - 1)) - (2 * outer));

        // Columns first, from each child's unconstrained width; then rows, measuring each child at its column width.
        // A projected width reuses the settled intrinsic widths and leaves child measurements untouched.
        for (int index = 0; index < _slots.Count; index++)
        {
            var slot = _slots[index];
            float width = settled is not null ? settled._slots[index].IntrinsicWidth
                : slot.Control is { } child ? MeasureChild(child, new SizeF(float.PositiveInfinity, float.PositiveInfinity)).Width : 0;
            _slots[index] = slot with { IntrinsicWidth = width };
        }

        SizeTracks(columnTracks, widths, GridLength.Share(), room.Width, horizontal: true, gap);
        ResponsiveChildren = false;
        for (int index = 0; index < _slots.Count; index++)
        {
            var slot = _slots[index];
            if (slot.Control is not { } child) { continue; }
            float width = Extent(columnTracks, slot.Column, slot.ColumnSpan, gap);
            var desired = settled is null ? MeasureChild(child, new SizeF(width, float.PositiveInfinity)) : child.DesiredSize;
            if (projectHeight is not null || child.HasWidthDependentAutoHeight)
            {
                float x = left + outer + Offset(columnTracks, slot.Column, gap);
                float? responsive = projectHeight is null ? child.HeightForAlignedWidth(x, width, desired)
                    : projectHeight(child, x, width, desired);
                if (responsive is { } height)
                {
                    ResponsiveChildren = true;
                    desired.Height = height;
                }
            }
            _slots[index] = slot with { MeasuredHeight = desired.Height };
        }

        SizeTracks(rowTracks, heights, GridLength.Auto, room.Height, horizontal: false, gap);
        return new SizeF(
            Sum(columnTracks) + (gap * (columns - 1)) + (2 * outer), Sum(rowTracks) + (gap * Math.Max(0, rowCount - 1)) + (2 * outer));

        SizeF MeasureChild(Control child, SizeF offer) => project is null ? child.Measure(offer) : project(child, offer);
    }

    internal delegate float? ProjectHeight(Control child, float x, float width, SizeF desired);

    internal bool SameSeparatorGeometry(GridLayout other) =>
        Columns.SequenceEqual(other.Columns) && Rows.SequenceEqual(other.Rows) &&
        _slots.Count == other._slots.Count && SameSpanPlacement(other);

    private bool SameSpanPlacement(GridLayout other)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            var first = _slots[i];
            var second = other._slots[i];
            if (first.Row != second.Row || first.Column != second.Column ||
                first.RowSpan != second.RowSpan || first.ColumnSpan != second.ColumnSpan) { return false; }
        }
        return true;
    }

    /// <summary>Gets the content-area rectangle of a slot, after sizing.</summary>
    public RectangleF CellBounds(in GridSlot slot, float gap, float outer, PointF origin) => new(
        origin.X + outer + Offset(Columns, slot.Column, gap),
        origin.Y + outer + Offset(Rows, slot.Row, gap),
        Extent(Columns, slot.Column, slot.ColumnSpan, gap),
        Extent(Rows, slot.Row, slot.RowSpan, gap));

    /// <summary>Gets the offset of the edge after <paramref name="index"/> tracks, gaps included.</summary>
    public static float Offset(ReadOnlySpan<float> tracks, int index, float gap)
    {
        var offset = 0f;
        for (var track = 0; track < index && track < tracks.Length; track++)
        {
            offset += tracks[track] + gap;
        }

        return offset;
    }

    // Fixed tracks keep their size; fit-to-content tracks take their largest single-track child, then share out what
    // spanning children still need; shares divide the remaining room by weight, or fit content when room is unbounded.
    private void SizeTracks(
        Span<float> tracks, IReadOnlyList<GridLength> lengths, GridLength fallback, float room, bool horizontal, float gap)
    {
        float fixedAndFitted = 0, weights = 0;
        for (var index = 0; index < tracks.Length; index++)
        {
            var length = index < lengths.Count ? lengths[index] : fallback;
            tracks[index] = length.Kind == GridLengthKind.Fixed ? length.Value : 0;
        }

        foreach (var slot in _slots)
        {
            if ((horizontal ? slot.ColumnSpan : slot.RowSpan) == 1)
            {
                var index = horizontal ? slot.Column : slot.Row;
                if (Fits(lengths, fallback, index, room))
                {
                    tracks[index] = MathF.Max(tracks[index], Desired(slot, horizontal));
                }
            }
        }

        foreach (var slot in _slots)
        {
            var span = horizontal ? slot.ColumnSpan : slot.RowSpan;
            var start = horizontal ? slot.Column : slot.Row;
            if (span > 1)
            {
                SpreadExcess(tracks, lengths, fallback, start, span, Desired(slot, horizontal) - Extent(tracks, start, span, gap), room);
            }
        }

        for (var index = 0; index < tracks.Length; index++)
        {
            var length = index < lengths.Count ? lengths[index] : fallback;
            if (length.Kind == GridLengthKind.Share && float.IsFinite(room))
            {
                weights += length.Value;
            }
            else
            {
                fixedAndFitted += tracks[index];
            }
        }

        var remaining = MathF.Max(0, room - fixedAndFitted);
        for (var index = 0; index < tracks.Length && weights > 0; index++)
        {
            var length = index < lengths.Count ? lengths[index] : fallback;
            if (length.Kind == GridLengthKind.Share)
            {
                tracks[index] = remaining * length.Value / weights;
            }
        }
    }

    private static void SpreadExcess(
        Span<float> tracks, IReadOnlyList<GridLength> lengths, GridLength fallback, int start, int span, float excess, float room)
    {
        if (excess <= 0)
        {
            return;
        }

        var fitting = 0;
        for (var index = start; index < start + span && index < tracks.Length; index++)
        {
            fitting += Fits(lengths, fallback, index, room) ? 1 : 0;
        }

        for (var index = start; index < start + span && index < tracks.Length && fitting > 0; index++)
        {
            if (Fits(lengths, fallback, index, room))
            {
                tracks[index] += excess / fitting;
            }
        }
    }

    // A track sized by content: fit-to-content, or a share while the room is unbounded.
    private static bool Fits(IReadOnlyList<GridLength> lengths, GridLength fallback, int index, float room)
    {
        var length = index < lengths.Count ? lengths[index] : fallback;
        return length.Kind == GridLengthKind.Auto || (length.Kind == GridLengthKind.Share && !float.IsFinite(room));
    }

    private static float Desired(in GridSlot slot, bool horizontal) => horizontal ? slot.IntrinsicWidth : slot.MeasuredHeight;

    private static float Extent(ReadOnlySpan<float> tracks, int start, int span, float gap)
    {
        var extent = 0f;
        for (var index = start; index < start + span && index < tracks.Length; index++)
        {
            extent += tracks[index] + (index > start ? gap : 0);
        }

        return extent;
    }

    private static float Sum(ReadOnlySpan<float> tracks)
    {
        var sum = 0f;
        foreach (var track in tracks)
        {
            sum += track;
        }

        return sum;
    }

    // Grows only: a smaller layout uses the front of the array, so changing track counts allocates nothing once warm.
    private static void Ensure(ref float[] tracks, int count)
    {
        if (tracks.Length < count)
        {
            tracks = new float[Math.Max(count, tracks.Length * 2)];
        }
    }

    private bool Free(int row, int column, int span, int rowSpan)
    {
        int occupiedEnd = (int)Math.Min((long)row + rowSpan, _occupiedRows);
        for (var r = row; r < occupiedEnd; r++)
        {
            for (var c = column; c < column + span; c++)
            {
                if (_occupied[r][c])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void Add(Control control, int row, int column, IGridCell? cell, int columns)
    {
        var span = Math.Min(cell?.ColumnSpan ?? 1, columns - column);
        var rowSpan = cell?.RowSpan ?? 1;
        int rowEnd = checked(row + rowSpan);
        while (_occupiedRows < rowEnd)
        {
            if (_occupiedRows == _occupied.Count)
            {
                _occupied.Add(new bool[columns]);
            }

            _occupiedRows++;
        }

        for (var r = row; r < rowEnd; r++)
        {
            for (var c = column; c < column + span; c++)
            {
                _occupied[r][c] = true;
            }
        }

        _slots.Add(new GridSlot(control, row, column, span, rowSpan));
    }
}

/// <summary>Where one visible child of a grid is placed.</summary>
/// <remarks>The control is dropped once the layout pass that needs it ends, so the cache never keeps an ended child alive.</remarks>
internal readonly record struct GridSlot(Control? Control, int Row, int Column, int ColumnSpan, int RowSpan,
    float IntrinsicWidth = 0, float MeasuredHeight = 0);
