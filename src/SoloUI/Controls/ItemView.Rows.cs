using System.Drawing;

namespace SoloUI.Controls;

/// <content>
/// Rows: fixed at the theme's row height, scrolled by the view's own exact offset, which the vertical scroll bar part
/// mirrors, read from the source only when they come into view or are reported changed, and painted from one cache that
/// holds each visible row's text and, for tables, its cells. Row edges are computed from the row's position in double
/// precision and rounded to physical pixels, so rows stay exact and gapless at ten million items and at fractional scales,
/// and painting, hit testing, revealing and editing all use the same edges.
/// </content>
public abstract partial class ItemView
{
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, Visible = false };
    private int[] _cachedIndex = [];
    private string[] _cachedText = [];
    private ColumnCache?[] _cachedCells = [];
    private int[] _spareIndex = [];
    private string[] _spareText = [];
    private ColumnCache?[] _spareCells = [];
    private bool[] _cellsTaken = [];
    private int _rowCacheVersion;
    private bool _loadingRows;
    private bool _retryRowsPosted;
    private ScrollPosition _scroll;
    private int _settledRowCount;
    private bool _syncingBar;
    private int _hover = -1;

    /// <summary>Gets the height above the rows taken by a header, as a table's column headers.</summary>
    private protected virtual float HeaderHeight => 0;

    /// <summary>Gets the height below the rows taken by a horizontal scroll bar, as a wide table's.</summary>
    private protected virtual float FooterHeight => 0;

    /// <summary>Gets the row height.</summary>
    private protected float RowHeight => EffectiveTheme.Metrics.RowHeight;

    /// <summary>Gets the area the rows are painted in, below any header and beside the scroll bar.</summary>
    private protected RectangleF RowArea
    {
        get
        {
            var bounds = LocalBounds;
            var bar = _vertical.Visible ? _vertical.Bounds.Width : 0;
            var height = MathF.Max(0, bounds.Height - HeaderHeight - FooterHeight);
            return new RectangleF(0, HeaderHeight, MathF.Max(0, bounds.Width - bar), height);
        }
    }

    /// <summary>Gets the first visible row.</summary>
    private protected int FirstVisibleRow => FirstRowAt(RenderedScroll, ItemCount);

    private int FirstRowAt(double scroll, int count)
    {
        var height = RowHeight;
        if (height <= 0) { return 0; }

        var first = (long)Math.Floor(scroll / height);
        if (RowOffset(first + 1, scroll) <= 0) { first++; }
        return (int)Math.Clamp(first, 0, Math.Max(0, count - 1));
    }

    /// <summary>Returns the row under a control-local point, or -1 outside a visible item.</summary>
    public int HitTestRow(PointF point) => RowAt(point);

    /// <summary>Gets the hovered row, or -1.</summary>
    private protected int HoverRow
    {
        get => IsPointerOver ? _hover : -1;
        set
        {
            if (_hover != value)
            {
                int previous = _hover;
                _hover = value;
                if ((uint)previous < (uint)ItemCount) { InvalidateRegion(VisibleItemBounds(previous)); }
                if ((uint)value < (uint)ItemCount) { InvalidateRegion(VisibleItemBounds(value)); }
            }
        }
    }

    /// <summary>Gets the number of cache slots, each holding one visible row.</summary>
    private protected int CacheLength => _cachedIndex.Length;

    /// <inheritdoc/>
    protected internal override bool PaintsOwnFocusIndicator => true;

    // The offset painted: the exact one rounded to a whole physical pixel, so content edges stay on pixels.
    private double RenderedScroll
    {
        get
        {
            var scale = (double)(Surface?.Scale ?? 1f);
            return _scroll.Pixels((float)scale) / scale;
        }
    }

    private double MaxScroll => Math.Max(0, (ItemCount * (double)RowHeight) - RowArea.Height);

    private protected double ToolboxRenderedScroll => RenderedScroll;

    private protected ScrollBar VerticalBar => _vertical;

    private protected ScrollPosition RowScrollPosition => _scroll;

    private protected bool HasStableToolboxRowArea(int count) => _vertical.Visible == (count * (double)RowHeight > RowArea.Height);

    /// <summary>Scrolls as little as needed to show the item at <paramref name="index"/> whole.</summary>
    /// <param name="index">The item's position.</param>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public void ScrollIntoView(int index)
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (index < 0 || index >= ItemCount)
        {
            return;
        }

        RevealItem(index);
    }

    private protected virtual void RevealItem(int index)
    {
        var height = (double)RowHeight;
        var top = index * height;
        var viewport = RowArea.Height;
        if (_scroll.SubtractFrom(top) < 0)
        {
            _ = SetScroll(top);
        }
        else if (_scroll.SubtractFrom(top + height - viewport) > 0)
        {
            _ = SetScroll(top + height - viewport);
        }
    }

    /// <summary>Gets the bounds of the row at <paramref name="index"/>, in the view's coordinates, at its rounded edges.</summary>
    private protected RectangleF RowBounds(int index) => RowBounds(index, RowArea);

    private protected RectangleF RowBounds(int index, RectangleF area) => RowBounds(index, area, RenderedScroll);

    private protected RectangleF RowBounds(int index, RectangleF area, double scroll)
    {
        var top = RowOffset(index, scroll);
        return new RectangleF(area.X, area.Y + top, area.Width, RowOffset(index + 1L, scroll) - top);
    }

    /// <summary>Gets the row under <paramref name="point"/>, in the view's coordinates, or -1.</summary>
    private protected virtual int RowAt(PointF point)
    {
        var area = RowArea;
        var height = RowHeight;
        if (!area.Contains(point) || height <= 0)
        {
            return -1;
        }

        // The arithmetic guess, corrected by the rounded edges the row was painted with.
        var y = point.Y - area.Y;
        var row = (long)Math.Floor((y + RenderedScroll) / height);
        if (row > 0 && y < RowOffset(row))
        {
            row--;
        }
        else if (y >= RowOffset(row + 1))
        {
            row++;
        }

        return row >= 0 && row < ItemCount ? (int)row : -1;
    }

    /// <summary>Moves the scroll offset by <paramref name="delta"/>, within the rows, returning how far it moved.</summary>
    private protected double ScrollRowsBy(double delta)
    {
        double before = RenderedScroll;
        double consumed = _scroll.Move(delta, MaxScroll);
        if (consumed != 0) { PublishScroll(before); }
        return consumed;
    }

    /// <summary>Gets the cached text of a visible item; rows are read before painting, never while painting.</summary>
    private protected string CachedText(int index) => CachedSlot(index) is var slot and >= 0 ? _cachedText[slot] : string.Empty;

    /// <summary>Gets the cache slot holding a visible item, or -1 when it is not read.</summary>
    private protected int CachedSlot(int index)
    {
        if (_cachedIndex.Length == 0 || index < 0)
        {
            return -1;
        }

        var slot = index % _cachedIndex.Length;
        return _cachedIndex[slot] == index ? slot : -1;
    }

    /// <summary>Gets the item a cache slot holds, or -1.</summary>
    private protected int CachedIndexAt(int slot) => _cachedIndex[slot];

    /// <summary>Gets the text of a cached column, or empty when it is outside the current viewport.</summary>
    private protected string CachedCellAt(int slot, int column) => _cachedCells[slot]?.Get(column) ?? string.Empty;

    private protected void LoadCells(
        TableSource source, int row, int slot, int[] columns, (int First, int End) viewport, bool replacingRow)
    {
        if (viewport.First != viewport.End || _cachedCells[slot] is not null)
        {
            (_cachedCells[slot] ??= new()).Read(this, source, row, columns, viewport, replacingRow);
        }
    }

    /// <summary>Reads one row into its slot; tables read their cells here.</summary>
    private protected virtual void LoadRow(int index, int slot, ItemSource source, bool replacingRow)
    {
        if (replacingRow) { _cachedText[slot] = source.GetText(index); }
    }

    private protected virtual string ReadCell(TableSource source, int row, int column) => source.GetCell(row, column);

    /// <summary>Called after the rows scrolled, as a table's editor follows its cell.</summary>
    private protected virtual void RowsScrolled()
    {
    }

    private protected virtual void ConfigureRowViewport()
    {
    }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => MeasureRowViewport(available, HeaderHeight);

    private protected SizeF MeasureRowViewport(SizeF available, float header)
    {
        var rows = Math.Min(ItemCount, 10);
        return new SizeF(available.Width, header + (rows * RowHeight));
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        _settledRowCount = ItemCount;
        var content = _settledRowCount * (double)RowHeight;
        var rows = RowViewportHeight(size.Height, FooterHeight);
        var scrolls = content > rows;
        _vertical.Visible = scrolls;
        _vertical.Maximum = (float)content;
        _vertical.ViewportSize = rows;
        _vertical.SmallChange = RowHeight;
        if (scrolls)
        {
            _vertical.ArrangeExact(VerticalBarSlot(size, rows));
        }

        ConfigureRowViewport();
        // Edge case: fewer items or a taller view leave the offset past the end; it comes back within the rows.
        double before = RenderedScroll;
        PreserveRowMetricAnchor(RowHeight, rows);
        bool clamped = _scroll.Clamp(MaxScroll);
        if (clamped || RenderedScroll != before) { PublishScroll(before); }
        else { ProjectScrollBar(); }
        LoadVisibleRows();
    }

    /// <summary>Forgets every cached row, so visible rows are read again.</summary>
    private protected void ForgetRows()
    {
        ForgetCachedRows();
        Invalidate(Affects.Measure);
    }

    private protected void ForgetCachedRows()
    {
        _rowCacheVersion++;
        Array.Fill(_cachedIndex, -1);
    }

    /// <summary>Forgets the cached rows of <paramref name="count"/> items at <paramref name="index"/>, reported changed.</summary>
    private protected void ForgetRows(int index, int count)
    {
        _rowCacheVersion++;
        for (var slot = 0; slot < _cachedIndex.Length; slot++)
        {
            if (_cachedIndex[slot] >= index && _cachedIndex[slot] - index < count)
            {
                _cachedIndex[slot] = -1;
            }
        }

        Invalidate(Affects.Measure);
    }

    /// <summary>Scrolls back to the first row, as a new source does.</summary>
    private protected void ResetScroll() => _ = SetScroll(0);

    private protected float RowViewportHeight(float height, float footer) => MathF.Max(0, height - HeaderHeight - footer);

    private protected RectangleF VerticalBarSlot(SizeF size, float rows)
    {
        float width = EffectiveTheme.Metrics.ScrollBarSize;
        return new(size.Width - width, HeaderHeight, width, rows);
    }

    /// <summary>
    /// Moves cached rows past <paramref name="index"/> by <paramref name="delta"/>, as items are inserted or removed: each
    /// row's text and cells move together to the slot of its new position, so items that stay visible are not read again.
    /// </summary>
    private void ShiftRows(int index, int delta)
    {
        _rowCacheVersion++;
        var length = _cachedIndex.Length;
        if (length == 0)
        {
            return;
        }

        if (_spareIndex.Length != length)
        {
            _spareIndex = new int[length];
            _spareText = new string[length];
            _spareCells = new ColumnCache[length];
            _cellsTaken = new bool[length];
        }

        Array.Fill(_spareIndex, -1);
        Array.Clear(_cellsTaken);
        for (var slot = 0; slot < length; slot++)
        {
            var cached = _cachedIndex[slot];
            if (cached < 0 || (delta < 0 && cached >= index && cached < index - delta))
            {
                continue;
            }

            var moved = cached >= index ? cached + delta : cached;
            var target = moved % length;

            // Edge case: two rows meeting in one slot, one of them long out of view; the first keeps it.
            if (_spareIndex[target] >= 0)
            {
                continue;
            }

            _spareIndex[target] = moved;
            _spareText[target] = _cachedText[slot];
            _spareCells[target] = _cachedCells[slot];
            _cellsTaken[slot] = true;
        }

        // Slots left empty take the cell storage nothing moved into, so no storage is shared or lost.
        var free = 0;
        for (var target = 0; target < length; target++)
        {
            if (_spareIndex[target] >= 0)
            {
                continue;
            }

            while (_cellsTaken[free])
            {
                free++;
            }

            _cellsTaken[free] = true;
            _spareCells[target] = _cachedCells[free];
            _spareText[target] = string.Empty;
        }

        (_cachedIndex, _spareIndex) = (_spareIndex, _cachedIndex);
        (_cachedText, _spareText) = (_spareText, _cachedText);
        (_cachedCells, _spareCells) = (_spareCells, _cachedCells);
        Invalidate(Affects.Measure);
    }

    // The top of row index relative to the rows area, rounded to a whole physical pixel; exact in double at any count.
    private float RowOffset(long index) => RowOffset(index, RenderedScroll);

    private float RowOffset(long index, double scroll)
    {
        var scale = (double)(Surface?.Scale ?? 1f);
        var y = (index * (double)RowHeight) - scroll;
        return (float)(scale > 0 ? Math.Floor((y * scale) + 0.5) / scale : y);
    }

    private void InitializeRows()
    {
        Composition.Add(_preparedRows, CompositionLayer.Content);
        Composition.Add(new RowVisual(this), CompositionLayer.Content);
        _vertical.InternalValueChanged = static bar =>
        {
            // The user dragged the bar or clicked its track; the view's own offset follows.
            if (bar.Parent is ItemView { _syncingBar: false } view)
            {
                _ = view.SetScroll(bar.Value);
            }
        };
        _vertical.WheelMovementByOwner = ScrollRowsBy;
        AddPart(_vertical, above: true);
    }

    // Sets the exact offset within the rows; the bar shows it, and the rows that came into view are read.
    /// <summary>Gets or restores the vertical viewport position in device-independent pixels.</summary>
    public double VerticalScrollOffset
    {
        get => RenderedScroll;
        set => SetScroll(double.IsFinite(value) ? value : 0);
    }

    private bool SetScroll(double wanted)
    {
        var before = RenderedScroll;
        var value = Math.Clamp(wanted, 0, MaxScroll);
        bool changed = _scroll.SubtractFrom(value) != 0;
        _scroll.Set(value, MaxScroll);
        if (changed) { PublishScroll(before); }
        return changed;
    }

    private void PublishScroll(double before)
    {
        if (RenderedScroll != before)
        {
            _inspectorViewportRevision++;
            Surface?.ScrollChanged();
        }
        ProjectScrollBar();
        LoadVisibleRows();
        var after = RenderedScroll;
        if (after != before && !RecordRowScroll(before, after)) { Invalidate(Affects.Paint); }
        RowsScrolled();
    }

    private void ProjectScrollBar()
    {
        bool wasSyncingBar = _syncingBar;
        _syncingBar = true;
        try { _vertical.Value = (float)_scroll.Value; }
        finally { _syncingBar = wasSyncingBar; }
    }

    private bool RecordRowScroll(double before, double after)
    {
        if (Surface is not { } surface) { return false; }
        var movement = Math.Round((before - after) * surface.Scale);
        return Math.Abs(movement) < ScrollCopyArea.Height
            && surface.RecordScroll(this, new Point(0, (int)movement), surface.Scale);
    }

    // Reads the visible rows the cache does not hold, growing it to the rows that fit plus one partly shown at each end.
    private protected void LoadVisibleRows()
    {
        if (_loadingRows)
        {
            ForgetRows();
            return;
        }

        _loadingRows = true;
        try { ReadVisibleRows(); }
        finally { _loadingRows = false; }
    }

    private void ReadVisibleRows()
    {
        var height = RowHeight;
        var area = RowArea;
        var clip = RectangleF.Intersect(area, VisibleLocalBounds);
        var available = clip.Height;
        if (Source is not { } source || height <= 0 || available <= 0)
        {
            return;
        }

        var visible = Math.Min(source.Count, (int)MathF.Ceiling(available / height) + 2);
        EnsureCache(visible);
        var first = FirstRowAt(RenderedScroll + (clip.Top - area.Top), source.Count);
        var last = first + Math.Min(visible, source.Count - first);
        var version = _rowCacheVersion;
        for (var index = first; index < last; index++)
        {
            var slot = index % _cachedIndex.Length;
            var replacingRow = _cachedIndex[slot] != index;
            LoadRow(index, slot, source, replacingRow);
            if (version != _rowCacheVersion)
            {
                ForgetRows();
                PostRowRetry();
                return;
            }
            _cachedIndex[slot] = index;
        }
    }

    private void PostRowRetry()
    {
        if (_retryRowsPosted || IsDisposingOrDisposed || HostApplication is not { } application) { return; }
        _retryRowsPosted = true;
        application.Dispatcher.Post(() =>
        {
            _retryRowsPosted = false;
            if (!IsDisposingOrDisposed && HostApplication == application)
            {
                Invalidate(Affects.Measure | Affects.Paint);
            }
        });
    }

    private Application? HostApplication => Surface?.Host?.Application;

    // The ring grows to the visible row count; individual rows retain only the visible cell storage.
    private void EnsureCache(int capacity)
    {
        if (_cachedIndex.Length >= capacity)
        {
            return;
        }

        var length = Math.Max(capacity, _cachedIndex.Length);
        _cachedIndex = new int[length];
        _cachedText = new string[length];
        _cachedCells = new ColumnCache[length];
        Array.Fill(_cachedIndex, -1);
        Array.Fill(_cachedText, string.Empty);
    }
}
