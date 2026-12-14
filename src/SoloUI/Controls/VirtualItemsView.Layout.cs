using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public abstract partial class VirtualItemsView
{
    private readonly SortedList<int, float> _sizes = new();
    private float _estimatedHeight;
    private float _itemWidth;
    private float _gap;
    private int _columns = 1;
    private bool _estimated;
    private SettledItems? _settledItems;

    private protected abstract (float Width, float Height, float Gap, bool Estimated) ItemGeometry(float width);

    internal int RealizedCount => _items.Count;

    private int RowCount => (int)(((long)ItemCount + _columns - 1) / _columns);
    private double Stride => _estimatedHeight + (double)_gap;
    private double Height => Math.Max(0, Top(RowCount) - _gap);

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size) =>
        InTreeOperation((View: this, Size: size), static state =>
        {
            state.View.ArrangeItems(state.Size);
            return default;
        }).ThrowIfAny();

    private void ArrangeItems(SizeF size)
    {
        _settledItems = null;
        var surface = Surface;
        int attachment = Attachment;
        int revision = _revision;
        var source = _source;
        var version = source?.OrderVersion;
        var order = source?.GetOrderSnapshot();
        if (surface is null || source is null || order is null)
        {
            bool arranged = ArrangeRows(size, source, version, order, out var rows);
            _previousCopy.Clear();
            if (arranged && surface is not null) { CaptureSettledItems(surface, source, version, revision, attachment, 0, rows); }
            return;
        }

        bool trial = BeginCopy(surface, source, order, size);
        bool complete = false;
        PlacedRows placed;
        try { complete = ArrangeRows(size, source, version, order, out placed); }
        finally { FinishCopy(surface, source, order, complete && Surface == surface, trial); }
        if (complete) { CaptureSettledItems(surface, source, version, revision, attachment, order.Count, placed); }
    }

    private bool ArrangeRows(SizeF size, ItemSource? source, int? version, IItemOrderSnapshot? order, out PlacedRows placed)
    {
        placed = default;
        var frame = ++_layout;
        var revision = _revision;
        if (_lastOrderVersion != version)
        {
            _lastOrderVersion = version;
            _restoreAnchor = _anchorKey is not null;
            _sizes.Clear();
        }
        ConfigureGeometry(size, _bar.Visible ? BarWidth(size) : size.Width);
        var bar = Height > size.Height;
        if (bar != _bar.Visible) { ConfigureGeometry(size, bar ? BarWidth(size) : size.Width); }
        UpdateViewportMetrics();
        RestoreAnchor(order);

        if (source is not null && order is { Count: > 0 } && _generator is { } generator && _area.Width > 0 && _area.Height > 0)
        {
            var anchor = RowAtRelativePosition(0);
            var anchorOffset = -_viewport.RelativePixelsY(Top(anchor)) / _viewport.Scale;
            var fullWidthOverflow = false;
            while (true)
            {
                if (!MeasureVisible(source, order, generator, frame, revision, version, anchor, anchorOffset))
                {
                    AbortArrangement();
                    return false;
                }
                var overflow = Height > size.Height;
                if (!bar && overflow) { fullWidthOverflow = true; }
                if (overflow == bar || bar && fullWidthOverflow) { break; }

                // Decide from the measured viewport before changing width. A full-width overflow forces the bar.
                bar = overflow;
                ConfigureGeometry(size, bar ? BarWidth(size) : size.Width);
                frame = ++_layout;
                anchor = Math.Min(anchor, RowCount - 1);
                UpdateViewportMetrics();
                _viewport.SetDuringLayout(0, Top(anchor) + anchorOffset);
            }
        }

        LayoutScrollbar(size, bar);
        placed = PlaceItems(frame, source, revision, version);
        if (!IsCurrent(source, revision, version)) { AbortArrangement(); return false; }
        if (order is { Count: > 0 })
        {
            var row = RowAtRelativePosition(0);
            _anchorKey = order.GetKey(row * _columns);
            _anchorOffset = -_viewport.RelativePixelsY(Top(row)) / _viewport.Scale;
        }
        return true;
    }

    private bool MeasureVisible(ItemSource source, IItemOrderSnapshot order, VirtualItemGenerator generator,
        int frame, int revision, int? version, int anchor, double anchorOffset)
    {
        while (true)
        {
            var (first, end) = VisibleItems();
            MarkSurvivors(source, order, first, end, frame);
            var changed = false;
            for (var index = first; index < end; index++)
            {
                var item = RealizeItem(source, order, generator, index, frame, revision, version);
                if (!IsCurrent(source, revision, version)) { return false; }
                if (item is null || item.Measured == frame) { continue; }
                item.Measured = frame;
                changed |= MeasureItem(item, index);
                if (!IsCurrent(source, revision, version)) { return false; }
            }
            if (!changed) { return true; }
            UpdateViewportMetrics();
            _viewport.SetDuringLayout(0, Top(anchor) + anchorOffset);
            if (VisibleItems() == (first, end) && !NeedsMeasurement(frame, first, end)) { return true; }
        }
    }

    private void RestoreAnchor(IItemOrderSnapshot? order)
    {
        if (!_restoreAnchor) { return; }
        _restoreAnchor = false;
        if (_anchorKey is long key && order?.IndexOfKey(key) is int index && index >= 0)
        {
            _viewport.SetDuringLayout(0, Top(index / _columns) + _anchorOffset);
        }
    }

    private void ConfigureGeometry(SizeF size, float width)
    {
        _area = new(width, size.Height);
        var geometry = ItemGeometry(width);
        var columns = Math.Max(1, (int)Math.Min(int.MaxValue, Math.Floor((width + (double)geometry.Gap) /
            (Math.Max(1, geometry.Width) + (double)geometry.Gap))));
        if (_itemWidth != geometry.Width || _estimatedHeight != geometry.Height || _gap != geometry.Gap ||
            _columns != columns || _estimated != geometry.Estimated)
        {
            _sizes.Clear();
        }
        (_itemWidth, _estimatedHeight, _gap, _columns, _estimated) =
            (geometry.Width, geometry.Height, geometry.Gap, columns, geometry.Estimated);
    }

    private float BarWidth(SizeF size) => Math.Max(0, size.Width - EffectiveTheme.Metrics.ScrollBarSize);

    private void LayoutScrollbar(SizeF size, bool bar)
    {
        _bar.Visible = bar;
        if (bar)
        {
            var x = BarWidth(size);
            _bar.ArrangeExact(new(x, 0, size.Width - x, size.Height));
        }
    }

    private void UpdateViewportMetrics() =>
        _viewport.SetGeometry(_area.Width, Height, _area, Surface?.Scale ?? 1);

    private (int First, int End) VisibleItems()
    {
        var clip = VisibleLocalBounds;
        if (clip.Height <= 0) { return (0, 0); }
        var first = RowAtRelativePosition(clip.Top);
        var last = RowAtRelativePosition(Math.Min(clip.Bottom, _area.Height));
        return (first * _columns, (int)Math.Min(ItemCount, (last + 1L) * _columns));
    }

    private int RowAtRelativePosition(double position)
    {
        double pixel = position * _viewport.Scale;
        var lo = 0;
        var hi = Math.Max(0, RowCount - 1);
        while (lo < hi)
        {
            var middle = (int)((lo + (long)hi + 1) / 2);
            if (_viewport.RelativePixelsY(Top(middle)) <= pixel) { lo = middle; }
            else { hi = middle - 1; }
        }
        return lo;
    }

    private double Top(int row)
    {
        var top = row * Stride;
        for (var i = 0; i < _sizes.Count && _sizes.Keys[i] < row; i++)
        {
            top += _sizes.Values[i] - _estimatedHeight;
        }
        return top;
    }

    private double Extent(int row) => _sizes.TryGetValue(row, out var size) ? size : _estimatedHeight;

    private RectangleF ItemBounds(int index)
    {
        var row = index / _columns;
        var left = (float)((index % _columns) * (_itemWidth + (double)_gap));
        double top = Top(row);
        float scale = _viewport.Scale;
        var y = LayoutRounding.LogicalEdge(LayoutRounding.RoundPhysical(_viewport.RelativePixelsY(top)), scale);
        var bottom = LayoutRounding.LogicalEdge(LayoutRounding.RoundPhysical(_viewport.RelativePixelsY(top + Extent(row))), scale);
        return new(left, y, _itemWidth, bottom - y);
    }

    private bool MeasureItem(RealizedItem item, int index)
    {
        var measured = item.Control.Measure(new SizeF(_itemWidth, _estimated ? float.PositiveInfinity : _estimatedHeight));
        if (!_estimated) { return false; }
        var height = float.IsFinite(measured.Height) && measured.Height > 0 ? Math.Max(1, measured.Height) : _estimatedHeight;
        if (height == Extent(index)) { return false; }
        if (height == _estimatedHeight) { _sizes.Remove(index); }
        else
        {
            _sizes[index] = height;
            var maxMeasurements = Math.Max(512d, Math.Ceiling(_area.Height) + 2);
            if (_sizes.Count > maxMeasurements)
            {
                var left = index - (long)_sizes.Keys[0];
                var right = _sizes.Keys[^1] - (long)index;
                _sizes.RemoveAt(left >= right ? 0 : _sizes.Count - 1);
            }
        }
        return true;
    }

    private bool NeedsMeasurement(int frame, int first, int end)
    {
        foreach (var item in _items)
        {
            if (item.Frame == frame && item.Index >= first && item.Index < end && item.Measured != frame) { return true; }
        }
        return false;
    }

    private protected override void RevealItem(int index)
    {
        var row = index / _columns;
        var top = Top(row);
        var end = top + Extent(row);
        if (_viewport.RelativePixelsY(top) < 0 || end - top >= _area.Height) { _viewport.Set(0, top); }
        else if (_viewport.RelativePixelsY(end) > _area.Height * (double)_viewport.Scale) { _viewport.Set(0, end - _area.Height); }
    }

    private protected override int RowAt(PointF point)
    {
        if (_itemWidth <= 0 || point.X < 0 || point.Y < 0 || point.X >= _area.Width || point.Y >= _area.Height) { return -1; }
        var row = RowAtRelativePosition(point.Y);
        var column = (int)(point.X / (_itemWidth + _gap));
        var index = (row * (long)_columns) + column;
        return column < _columns && index < ItemCount && ItemBounds((int)index).Contains(point) ? (int)index : -1;
    }

    private protected override int NavigationTarget(Key key, int count)
    {
        var current = Math.Max(0, FocusedIndex);
        var page = Math.Max(1, (int)(_area.Height / Math.Max(1, Stride)) - 1) * (long)_columns;
        var target = key switch
        {
            Key.Up => current - (long)_columns,
            Key.Down => FocusedIndex < 0 ? 0 : current + (long)_columns,
            Key.Left when _columns > 1 => Math.Max((current / _columns) * _columns, current - 1),
            Key.Right when _columns > 1 => current % _columns == _columns - 1 ? current : current + 1L,
            Key.Home => 0,
            Key.End => count - 1,
            Key.PageUp => current - page,
            Key.PageDown => current + page,
            _ => long.MinValue,
        };
        return target == long.MinValue ? -1 : (int)Math.Clamp(target, 0, count - 1L);
    }
}
