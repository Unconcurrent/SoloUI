using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>Displays a bounded viewport of real controls bound to indexed records.</summary>
public abstract partial class VirtualItemsView : ItemView
{
    /// <summary>Gets the common rich-item view declarations.</summary>
    public static new DesignTable<VirtualItemsView> DesignInfo { get; } =
        DesignTable.Extend<VirtualItemsView>(ItemView.DesignInfo, null)
            .Value(nameof(CacheSize), static view => view.CacheSize, static (view, value) => view.CacheSize = value,
                static (VirtualItemsView view, out int value) => (value = view.CacheSize) == view._cacheSize,
                static view => view.ResetCacheSize(), CodeWriters.WholeNumber)
            .CodeOnly(nameof(Items), "The ordered records belong to application code.")
            .CodeOnly(nameof(Generator), "The application generates the item controls.")
            .CodeOnly(nameof(ScrollOffset), "The position follows the live viewport.")
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    private readonly ScrollBar _bar = new() { Orientation = Orientation.Vertical, Visible = false };
    private readonly Scroll _viewport;
    private readonly PreparedRectangles _underlay;
    private readonly bool _focusOutline;
    private readonly List<RealizedItem> _items = [];
    private ItemSource? _source;
    private VirtualItemGenerator? _generator;
    private int? _cacheSize;
    internal const int DefaultCacheSize = 16;
    internal long DesignCacheSizeRevision { get; private set; }
    private int _generation;
    private int _revision;
    private int _layout;
    private bool _retryPosted;
    private SizeF _area;
    private long? _anchorKey;
    private double _anchorOffset;
    private bool _restoreAnchor;
    private int? _lastOrderVersion;
    private readonly Action _retry;
    private TextRecyclingGroup? _textRecyclingGroup;

    internal TextRecyclingGroup TextRecyclingGroup => _textRecyclingGroup ??= new();

    private protected VirtualItemsView(bool focusOutline = true) : base(painted: false)
    {
        _focusOutline = focusOutline;
        _underlay = new(PrepareItemUnderlay);
        AddPart(_bar, above: true);
        _viewport = new(null, _bar, OffsetMoved);
        Composition.Add(_viewport, CompositionLayer.Content);
        Composition.Add(_underlay, CompositionLayer.Content);
        _retry = RetryLayout;
    }

    /// <summary>Gets or sets the indexed record binding. It must publish an order snapshot with stable keys.</summary>
    public ItemSource? Items
    {
        get => _source;
        set
        {
            VerifyMutable();
            if (_source == value) { return; }
            if (value is not null && value.GetOrderSnapshot() is null)
            {
                throw new ArgumentException("A rich item binding needs an indexed record order.", nameof(value));
            }
            _source = value;
            ResetGeneratedItems();
            _anchorKey = null;
            _restoreAnchor = false;
            _lastOrderVersion = null;
            _viewport.Set(PointF.Empty);
            SourceReplaced();
        }
    }

    /// <summary>Gets or sets the synchronous generator for visible records.</summary>
    public VirtualItemGenerator? Generator
    {
        get => _generator;
        set
        {
            if (Set(ref _generator, value, Affects.Measure | Affects.Paint)) { ResetGeneratedItems(); }
        }
    }

    /// <summary>Gets or sets the number of idle offscreen controls retained for reuse. The default is 16.</summary>
    public int CacheSize
    {
        get => _cacheSize ?? DefaultCacheSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            SetCacheSize(value);
        }
    }

    /// <summary>Restores the default idle cache size.</summary>
    public void ResetCacheSize() => SetCacheSize(null);

    private void SetCacheSize(int? value)
    {
        if (Set(ref _cacheSize, value, Affects.Measure))
        {
            DesignCacheSizeRevision++;
            Window?.ActiveDesignSurface?.VirtualSettingsChanged?.Invoke(this);
        }
    }

    /// <summary>Gets or requests the vertical scroll offset in logical units.</summary>
    public float ScrollOffset
    {
        get { ObservePosition("read ScrollOffset during paint"); return _viewport.Rendered.Y; }
        set
        {
            VerifyMutable();
            _viewport.Set(new(0, value));
        }
    }

    private protected override ItemSource? Source => _source;

    internal override bool PaintsDescendantKeyboardFocus => true;

    internal override void InvalidateFocusPaint()
    {
        if (!HasOnlyStockUnderlay) { Invalidate(Affects.Paint); return; }
        Invalidate(Affects.None);
        foreach (var item in _items)
        {
            if (IsPresented(item) && (item.Index == FocusedIndex || IsSelected(item.Index)))
            {
                InvalidateRegion(RectangleF.Intersect(item.Bounds, ItemViewport));
            }
        }
    }

    internal bool CanProjectEmptyViewport => (_source is null || _settledItems is { Count: 0 }) &&
        _items.Count == 0 && !_bar.Visible &&
        (this is VirtualListView && HasOnlyStockUnderlay || this is VirtualGridView { HasStockGridOverlays: true });

    internal override bool HasLocalChildDamage(Control child) => child.RowOperationPin is not null && HasOnlyStockUnderlay;

    private protected bool HasOnlyStockUnderlay => HasStockGeneratedVisuals();

    private protected bool HasStockGeneratedVisuals(VisualPart? overlay = null)
    {
        if (CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is VisualPart && entry.Part != _underlay && entry.Part != overlay) { return false; }
            }
        }
        return true;
    }

    private protected override void PrepareRow(Visuals.Rows rows, Theme theme, int index, RectangleF row, Color foreground) { }

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) =>
        new(float.IsFinite(available.Width) ? available.Width : 0, float.IsFinite(available.Height) ? available.Height : RowHeight * 8);

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        foreach (var item in _items) { item.Dirty = true; }
        _sizes.Clear();
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        _viewport.ConsumeWheel(e, RowHeight, scrollsHorizontally: false, scrollsVertically: true);
        return default;
    }

    internal override bool SupportsTouchPanMomentum => true;

    internal override PointF ConsumeTouchPan(PointF amount) => _viewport.ConsumeTouchPan(amount, horizontal: false);

    private protected override void ItemsInserted(int index, int count) => OrderChanged();
    private protected override void ItemsRemoved(int index, int count) => OrderChanged();
    private protected override void ItemsReordered() => OrderChanged();

    private protected override void ItemsReset()
    {
        foreach (var item in _items) { item.Dirty = true; }
        OrderChanged();
    }

    private protected override void ItemsChanged(int index, int count)
    {
        var order = _source?.GetOrderSnapshot();
        bool changed = false;
        foreach (var item in _items)
        {
            if (item.Binding.Source == _source && order?.IndexOfKey(item.Binding.Key) is int at && at >= index && at - index < count)
            {
                item.Dirty = true;
                changed = true;
                if (IsPresented(item)) { InvalidateRegion(RectangleF.Intersect(item.Bounds, ItemViewport)); }
            }
        }
        _revision++;
        if (!HasOnlyStockUnderlay || _estimated) { QueueLayout(); }
        else { Invalidate(changed ? Affects.Measure : Affects.None); }
    }

    private void OrderChanged()
    {
        _revision++;
        _restoreAnchor = true;
        _sizes.Clear();
        QueueLayout();
    }

    private void ResetGeneratedItems()
    {
        _generation++;
        OrderChanged();
    }

    private protected void GeometryChanged() => OrderChanged();

    private void OffsetMoved(Point? delta, bool fromLayout)
    {
        if (!fromLayout)
        {
            _revision++;
            Invalidate(CanMoveRows ? Affects.Measure : Affects.Measure | Affects.Paint);
        }
    }

    private void QueueLayout()
    {
        if (IsDisposingOrDisposed) { return; }
        Invalidate(Affects.Measure | Affects.Paint);
        if (!_retryPosted && Surface?.Host is { } host)
        {
            _retryPosted = true;
            host.Application.Dispatcher.Post(_retry);
        }
    }

    private void RetryLayout()
    {
        _retryPosted = false;
        if (!IsDisposingOrDisposed) { Invalidate(Affects.Measure | Affects.Paint); }
    }

    private bool ContainsFocus(Control root) => IsWithin(root, Surface?.FocusedControl);

    private static bool IsWithin(Control root, Control? control)
    {
        for (var current = control; current is not null; current = current.Parent)
        {
            if (current == root) { return true; }
        }
        return false;
    }

    private protected override CleanupFailures ReleaseFrameworkState()
    {
        var failures = default(CleanupFailures);
        foreach (var item in _items)
        {
            if (item.Control.Parent == this) { item.Control.RowOperationPin = null; }
            else if (item.Operation.Count == 0) { failures.Capture(item, static current => DisposeDetached(current)); }
        }
        _items.Clear();
        _previousCopy.Clear();
        _currentCopy.Clear();
        _source = null;
        _generator = null;
        failures.Add(base.ReleaseFrameworkState());
        return failures;
    }
}
