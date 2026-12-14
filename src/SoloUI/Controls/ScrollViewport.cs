using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Clips one movable child. Compose fixed decoration as separate siblings outside this viewport.</summary>
/// <remarks>An opaque uniform backdrop can reuse pixels when the child tree translates exactly. Other cases repaint.</remarks>
public sealed class ScrollViewport : Control
{
    private readonly Control? _structuralOwner;
    private readonly Action<bool>? _notifyOwner;
    private readonly ContentSlot<Control> _slot;
    private SizeF? _extent;
    private PointF? _declaredOffset;

    /// <summary>Creates a viewport without scroll bars. The outer control arranges it and may supply fixed decoration.</summary>
    public ScrollViewport() : this(null, null, null, null) { }

    internal ScrollViewport(Control? owner, ScrollBar? horizontal, ScrollBar? vertical, Action<bool>? notifyOwner)
    {
        _structuralOwner = owner;
        _notifyOwner = notifyOwner;
        _slot = new(this);
        Scroller = new(horizontal, vertical, OffsetMoved);
        Composition.Add(Scroller, CompositionLayer.Content);
    }

    /// <summary>Gets the editable child and geometry declarations.</summary>
    public static new DesignTable<ScrollViewport> DesignInfo { get; } =
        DesignTable.Extend<ScrollViewport>(Control.DesignInfo, static () => new ScrollViewport())
            .Slot(nameof(Content), static viewport => viewport.Content, static (viewport, value) => viewport.Content = value)
            .Value(nameof(ContentExtent), static viewport => viewport.ContentExtent,
                static (viewport, value) => viewport.ContentExtent = value,
                static (ScrollViewport viewport, out SizeF value) => viewport.TryReadExtent(out value),
                static viewport => viewport.ResetContentExtent(), CodeWriters.Size)
            .Value(nameof(ScrollOffset), static viewport => viewport.ScrollOffset,
                static (viewport, value) => viewport.ScrollOffset = value,
                static (ScrollViewport viewport, out PointF value) => viewport.ReadDeclaredOffset(out value),
                static viewport => viewport.ResetScrollOffset(), CodeWriters.Point)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets the child that moves inside the viewport.</summary>
    public Control? Content { get => _slot.Content; set => _slot.Set(value); }

    /// <summary>Gets or sets the child's requested extent, in logical units. It fills each smaller dimension of the viewport.</summary>
    public SizeF ContentExtent
    {
        get => _extent.GetValueOrDefault();
        set
        {
            VerifyMutable();
            if (!float.IsFinite(value.Width) || !float.IsFinite(value.Height) || value.Width < 0 || value.Height < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            Set(ref _extent, (SizeF?)value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets the rendered offset. Setting it requests a clamped whole-pixel position.</summary>
    public PointF ScrollOffset
    {
        get { ObservePosition("read ScrollOffset during paint"); return Scroller.Rendered; }
        set
        {
            VerifyMutable();
            Scroll.Validate(value);
            _declaredOffset = value;
            Scroller.Set(value);
        }
    }

    /// <summary>Clears the declared extent so the child fills the viewport.</summary>
    public void ResetContentExtent() => Set(ref _extent, null, Affects.Measure | Affects.Paint);

    /// <summary>Clears the offset declaration and scrolls back to the origin.</summary>
    public void ResetScrollOffset()
    {
        VerifyMutable();
        _declaredOffset = null;
        Scroller.Set(PointF.Empty);
    }

    internal Scroll Scroller { get; }

    internal override Control StructuralOwner => _structuralOwner ?? this;

    internal override bool IsPlainPainter => true;
    internal override TouchGestures DirectTouchGestures => _structuralOwner is null ? TouchGestures.Pan : TouchGestures.None;

    internal override bool SupportsTouchPanMomentum => _structuralOwner is null;

    internal override PointF ConsumeTouchPan(PointF amount) =>
        _structuralOwner is null ? Scroller.ConsumeTouchPan(amount) : amount;

    internal void SetLayoutExtent(SizeF extent) => _extent = extent;

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available)
    {
        return ConstrainContentMeasure(available, Content?.Measure(ContentMeasureOffer(available)) ?? SizeF.Empty);
    }

    internal SizeF ContentMeasureOffer(SizeF available)
    {
        SizeF extent = ContentExtent;
        return new(Math.Max(available.Width, extent.Width), Math.Max(available.Height, extent.Height));
    }

    internal static SizeF ConstrainContentMeasure(SizeF available, SizeF child) =>
        new(Math.Min(available.Width, child.Width), Math.Min(available.Height, child.Height));

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        SizeF content = ContentExtent;
        var extent = new SizeF(Math.Max(size.Width, content.Width), Math.Max(size.Height, content.Height));
        Scroller.SetGeometry(extent, size, Surface?.Scale ?? 1);
        var surface = Surface;
        bool translating = surface?.BeginTranslation(this) == true;
        try
        {
            Content?.ArrangeAligned(new RectangleF(PointF.Empty, extent), horizontal: null, vertical: null,
                (Scroller.PixelX, Scroller.PixelY));
        }
        finally { if (translating) { surface?.EndTranslation(); } }
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (_structuralOwner is null) { Scroller.ConsumeWheel(e, EffectiveTheme.Metrics.RowHeight, true, true); }
        return default;
    }

    private void OffsetMoved(Point? displacement, bool fromLayout)
    {
        if (!fromLayout)
        {
            var area = ScrollCopyArea;
            bool recorded = Scroller.HasGeometry && displacement is { } pixels &&
                Math.Abs((long)pixels.X) < area.Width && Math.Abs((long)pixels.Y) < area.Height &&
                Surface?.RecordScroll(this, pixels, Scroller.Scale) == true;
            (_structuralOwner ?? this).Invalidate(recorded ? Affects.Measure : Affects.Measure | Affects.Paint);
        }
        _notifyOwner?.Invoke(fromLayout);
    }

    private bool ReadDeclaredOffset(out PointF value)
    {
        value = _declaredOffset.GetValueOrDefault();
        return _declaredOffset.HasValue;
    }

    private bool TryReadExtent(out SizeF value)
    {
        value = _extent.GetValueOrDefault();
        return _extent.HasValue;
    }

    internal override void RepairScroll(SurfaceRoot window, Rectangle overlap) =>
        AddStationaryPaint(window, this, overlap);

    // Every descendant took the exact same pixel displacement. Repaint the
    // bounds of any painter that can depend on window coordinates or the clip.
    private void AddStationaryPaint(SurfaceRoot window, Control parent, Rectangle overlap)
    {
        foreach (var child in parent.Children)
        {
            if (!child.Visible || !child.PhysicalBounds.IntersectsWith(overlap)) { continue; }
            var visible = Rectangle.Intersect(overlap, child.PhysicalBounds);
            if (child.ScrollPaintRefusal() is { } reason)
            {
                RecordRepair(child, reason);
                window.AddDamage(visible);
            }
            else { AddStationaryPaint(window, child, visible); }
        }
    }
}
