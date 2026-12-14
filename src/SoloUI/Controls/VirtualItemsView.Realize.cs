using System.Drawing;
using System.Runtime.InteropServices;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public abstract partial class VirtualItemsView
{
    private void MarkSurvivors(ItemSource source, IItemOrderSnapshot order, int first, int end, int frame)
    {
        foreach (var item in _items)
        {
            item.Frame = 0;
            item.Index = item.Binding.Source == source && item.Generation == _generation
                ? order.IndexOfKey(item.Binding.Key)
                : -1;
            if (item.Index >= first && item.Index < end && (!item.Dirty || IsPinned(item)) && item.Control.Parent == this)
            {
                item.Frame = frame;
            }
        }
    }

    private RealizedItem? RealizeItem(
        ItemSource source, IItemOrderSnapshot order, VirtualItemGenerator generator, int index, int frame, int revision, int? version)
    {
        RealizedItem? reuse = null;
        foreach (var item in _items)
        {
            if (item.Frame == frame)
            {
                if (item.Index == index) { return item; }
                continue;
            }
            if (item.Generation == _generation && item.Binding.Source == source && item.Control.Parent == this &&
                !IsPinned(item) && (reuse is null || item.Index == index || item.LastVisible < reuse.LastVisible && reuse.Index != index))
            {
                reuse = item;
            }
        }

        var binding = new VirtualItemBinding(source, order.GetKey(index), index);
        var generation = _generation;
        if (reuse is not null)
        {
            reuse = TakeForReuse(reuse);
            if (!IsCurrent(source, revision, version))
            {
                if (reuse is not null) { RetireDetached(reuse); }
                return null;
            }
        }

        if (reuse is not null) { Associate(reuse, binding, generation); }
        RealizedItem? accepted = null;
        try
        {
            var made = generator(binding, reuse?.Control) ?? throw new InvalidOperationException("The generator returned no control.");
            ValidateGeneratedControl(made);
            var item = reuse is not null && made == reuse.Control ? reuse : new RealizedItem(made, this);
            if (item != reuse) { Associate(item, binding, generation); }
            if (!IsCurrent(source, revision, version))
            {
                if (item != reuse) { RetireDetached(item); }
                return null;
            }

            item.Frame = frame;
            item.Operation.IsParked = false;
            _items.Add(item);
            accepted = item;
            AddPart(made, above: false);
            return item;
        }
        finally
        {
            if (reuse is not null && reuse != accepted) { RetireDetached(reuse); }
        }
    }

    private static void Associate(RealizedItem item, VirtualItemBinding binding, int generation)
    {
        item.Binding = binding;
        item.Index = binding.Index;
        item.Generation = generation;
        item.Measured = 0;
        item.Dirty = false;
        item.Control.RowOperationPin = item.Operation;
        item.Control.AdoptExistingBusyOperations(item.Operation);
    }

    private RealizedItem? TakeForReuse(RealizedItem item)
    {
        _items.Remove(item);
        var detached = false;
        try
        {
            RemovePart(item.Control);
            detached = item.Control.Parent is null && !item.Control.IsDisposingOrDisposed && item.Operation.Count == 0;
            return detached ? item : null;
        }
        finally
        {
            if (!detached) { RetireDetached(item); }
        }
    }

    private void RetireDetached(RealizedItem item)
    {
        item.Frame = 0;
        item.Operation.IsParked = true;
        if (item.Operation.Count != 0)
        {
            if (!IsDisposingOrDisposed) { _items.Add(item); }
            return;
        }
        DisposeDetached(item);
    }

    private static void DisposeDetached(RealizedItem item)
    {
        if (item.Control.RowOperationPin == item.Operation) { item.Control.RowOperationPin = null; }
        if (item.Control.Parent is null && !item.Control.IsDisposingOrDisposed) { item.Control.Dispose(); }
    }

    private void OperationSettled(RealizedItem item)
    {
        if (IsDisposingOrDisposed) { DisposeDetached(item); }
        else { QueueLayout(); }
    }

    private void ValidateGeneratedControl(Control made)
    {
        if (made == this || made.Parent is not null || made.IsDisposingOrDisposed || made is Window)
        {
            throw new InvalidOperationException("The generator must return a live detached item control.");
        }
    }

    private PlacedRows PlaceItems(int frame, ItemSource? source, int revision, int? version)
    {
        var idle = 0;
        var placed = new PlacedRows(frame);
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            if (item.Control.Parent != this)
            {
                if (item.Operation.Count != 0) { continue; }
                _items.RemoveAt(i);
                DisposeDetached(item);
                if (!IsCurrent(source, revision, version)) { return default; }
                continue;
            }
            if (item.Frame == frame && source is not null)
            {
                item.LastVisible = frame;
                item.Operation.IsParked = false;
                item.Bounds = ItemBounds(item.Index);
                item.Control.ArrangeExact(item.Bounds);
                placed.Present(item, ItemViewport);
            }
            else
            {
                bool pinned = IsPinned(item);
                if (pinned || item.Generation == _generation && item.Index >= 0 && idle++ < CacheSize)
                {
                    item.Operation.IsParked = true;
                    item.Control.ArrangeExact(RectangleF.Empty);
                    placed.Park(pinned);
                }
                else
                {
                    _items.RemoveAt(i);
                    try { RemovePart(item.Control); }
                    finally { RetireDetached(item); }
                }
            }
            if (!IsCurrent(source, revision, version)) { return default; }
        }
        return placed;
    }

    private protected override bool TryGetItemMenuIdentity(Control hit, PointF? point, out int index, out long? key)
    {
        var root = hit;
        while (root != this && root.Parent is { } parent && parent != this) { root = parent; }

        if (root == this) { return base.TryGetItemMenuIdentity(hit, point, out index, out key); }
        foreach (var item in _items)
        {
            if (item.Control != root) { continue; }
            key = item.Binding.Key;
            index = FindItemMenuKey(key.Value);
            return index >= 0 && item.Frame == _layout && !item.Operation.IsParked &&
                item.Generation == _generation && item.Binding.Source == _source &&
                (!point.HasValue || item.Bounds.Contains(point.Value));
        }

        if (point.HasValue) { return base.TryGetItemMenuIdentity(hit, point, out index, out key); }
        index = -1;
        key = null;
        return false;
    }

    private protected override RectangleF VisibleItemBounds(int index) =>
        RectangleF.Intersect(ItemBounds(index), new RectangleF(PointF.Empty, _area));

    private bool IsPinned(RealizedItem item) => item.Operation.Count != 0 || ContainsFocus(item.Control);

    private bool IsCurrent(ItemSource? source, int revision, int? version) =>
        !IsDisposingOrDisposed && source == _source && revision == _revision && source?.OrderVersion == version;

    private void AbortArrangement()
    {
        if (IsDisposingOrDisposed) { return; }
        ++_layout;
        for (var index = 0; index < _items.Count && !IsDisposingOrDisposed; index++)
        {
            var item = _items[index];
            if (item.Control.Parent == this)
            {
                item.Operation.IsParked = true;
                item.Control.ArrangeExact(RectangleF.Empty);
            }
        }
        QueueLayout();
    }

    internal IEnumerable<Control> DetachedGeneratedControls
    {
        get
        {
            foreach (var item in _items)
            {
                if (item.Control.Parent is null) { yield return item.Control; }
            }
        }
    }

    private protected ReadOnlySpan<RealizedItem> RealizedItems => CollectionsMarshal.AsSpan(_items);

    private protected RectangleF ItemViewport => new(PointF.Empty, _area);

    private protected bool IsPresented(RealizedItem item) => item.Frame == _layout && item.Control.Parent == this;

    private void PrepareItemUnderlay(PreparedRectangles marks, in PreparationContext context)
    {
        var theme = context.Theme;
        var focused = ReceivesKeyboard;
        var viewport = ItemViewport;
        foreach (var item in _items)
        {
            if (!IsPresented(item)) { continue; }
            var bounds = RectangleF.Intersect(item.Bounds, viewport);
            if (bounds.IsEmpty) { continue; }
            var fill = RowFill(item.Index, theme, focused);
            var outline = _focusOutline && focused && item.Index == FocusedIndex ? theme.Ring : Color.Empty;
            marks.Add(in bounds, fill, outline, theme.Metrics.FocusRingWidth);
        }
    }

    private protected bool ReceivesKeyboard =>
        Surface?.KeyboardRecipient is { HasKeyboardFocus: true } keyboard && IsWithin(this, keyboard);

    private Color RowFill(int index, Theme theme, bool focused)
    {
        if (IsSelected(index)) { return focused ? theme.Selection : theme.InactiveSelection; }
        return HoverRow == index ? theme.StateColor(theme.Background, VisualState.Hovered) : Color.Empty;
    }

    private protected sealed class RealizedItem
    {
        internal RealizedItem(Control control, VirtualItemsView owner)
        {
            Control = control;
            Operation = new(() => owner.OperationSettled(this));
        }

        internal Control Control { get; }
        internal OperationPin Operation { get; }
        internal VirtualItemBinding Binding { get; set; }
        internal int Index { get; set; }
        internal int Generation { get; set; }
        internal int Frame { get; set; }
        internal int Measured { get; set; }
        internal int LastVisible { get; set; }
        internal bool Dirty { get; set; }
        internal RectangleF Bounds { get; set; }
    }
}
