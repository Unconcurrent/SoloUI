using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal bool TryDesignMove(Point shift, out PointF location, out Rectangle bounds)
    {
        location = Location;
        bounds = _physicalBounds;
        if (_parent is not { } parent || _surface is not { } surface || _layoutDirty
            || !_lastSlotExact || _settledDock != Edges.None || !TryDesignContent(parent, out var content)
            || (_usesScrollPlacement && !HasFixedViewportMoveBoundary(parent, surface)) || !HasStableDesignAncestors(parent))
        {
            return false;
        }

        var placement = AnchorPlacement(out var anchorSize);
        if (anchorSize.IsEmpty || _lastSlot != DockAnchorLayout.AnchorSlot(this, content, placement, _desiredSize, anchorSize))
        {
            return false;
        }
        if (shift == Point.Empty) { return true; }

        var settled = ExactPlacement(_lastSlot);
        var reset = ReadDesignLocation(content, location);
        location = new PointF(
            (float)(location.X + ((double)settled.X - reset.X) + shift.X / (double)surface.Scale),
            (float)(location.Y + ((double)settled.Y - reset.Y) + shift.Y / (double)surface.Scale));
        if (!float.IsFinite(location.X) || !float.IsFinite(location.Y) || location == Location) { return false; }
        var proposed = ReadDesignLocation(content, location);
        if (_usesScrollPlacement)
        {
            var edges = ScrolledEdges(proposed, surface.Scale, parent._layoutPhysicalOrigin, default);
            if (!TryScrolledRectangle(edges, out bounds)) { return false; }
        }
        else { bounds = PhysicalRectangle(proposed, surface.Scale, parent._layoutPhysicalOrigin); }
        return bounds.Size == _physicalBounds.Size && (long)bounds.X == (long)_physicalBounds.X + shift.X
            && (long)bounds.Y == (long)_physicalBounds.Y + shift.Y && StableDesignParent(parent, location)
            && HasStableDesignSubtree(_usesScrollPlacement ? shift : null, surface.Scale, allowFixedItems: true);
    }

    // The fixed content panel absorbs the measure invalidation before it can change the outer viewport.
    private bool HasFixedViewportMoveBoundary(Control parent, SurfaceRoot surface) =>
        HasExplicitSize && IsStockViewportMoveTarget && (this is not ItemView || HasFixedItemMovePaint) &&
        parent is Panel && parent.IsStockDesignPanel() &&
        parent.HasExplicitSize && parent.Parent is ScrollViewport { StructuralOwner: ScrollView owner } &&
        owner.GetType() == typeof(ScrollView) && ReferenceEquals(owner.Content, parent) &&
        surface.Host is { } host && !WindowFrame.NeedsRootArrangement(surface.Owner, host.Configuration.Size);

    internal bool IsStockViewportMoveTarget
    {
        get
        {
            var type = GetType();
            return type == typeof(ScrollView) || type == typeof(TabView) || type == typeof(SplitView) ||
                this is ItemView { UsesStockDesignerViewport: true };
        }
    }

    private bool FitsDesignTranslation(Point shift, float scale)
    {
        var bounds = _physicalBounds;
        return _layoutPhysicalOrigin == (bounds.X, bounds.Y) &&
            LayoutRounding.NearestPhysical((double)_bounds.Width * scale) == bounds.Width &&
            LayoutRounding.NearestPhysical((double)_bounds.Height * scale) == bounds.Height &&
            (long)bounds.X + shift.X >= int.MinValue && (long)bounds.X + bounds.Width + shift.X <= int.MaxValue &&
            (long)bounds.Y + shift.Y >= int.MinValue && (long)bounds.Y + bounds.Height + shift.Y <= int.MaxValue;
    }

    private RectangleF ReadDesignLocation(RectangleF content, PointF location)
    {
        var margin = Margin;
        var placement = new RectangleF(location.X - margin.Left, location.Y - margin.Top, _desiredSize.Width, _desiredSize.Height);
        return ExactPlacement(DockAnchorLayout.AnchorSlot(this, content, placement, _desiredSize, content.Size));
    }

    private static bool TryDesignContent(Control parent, out RectangleF content)
    {
        if (parent is Window { UsesStandardDesignLayout: true } window)
        {
            content = window.ClientContentBounds;
            return true;
        }
        if (parent is Panel panel && parent.IsStockDesignPanel())
        {
            content = panel.DockContentBounds(parent.Bounds.Size);
            return true;
        }
        content = default;
        return false;
    }

    private bool StableDesignParent(Control parent, PointF proposed)
    {
        if (parent is Window || parent.HasExplicitSize) { return true; }
        bool checksAutoHeight = parent.Size.Height <= 0;
        if (checksAutoHeight && HasWidthDependentAutoHeight) { return false; }
        var extent = SizeF.Empty;
        foreach (var sibling in parent.PublicChildren)
        {
            if (ReferenceEquals(sibling, this) || !sibling.Visible) { continue; }
            if (sibling.Dock != Edges.None || sibling.IsMeasureDirty || checksAutoHeight && sibling.HasWidthDependentAutoHeight)
            {
                return false;
            }
            var slot = sibling.AnchorPlacement(out _);
            extent.Width = MathF.Max(extent.Width, slot.Right);
            extent.Height = MathF.Max(extent.Height, slot.Bottom);
        }
        var before = AnchorPlacement(out _);
        var afterRight = proposed.X - Margin.Left + before.Width;
        var afterBottom = proposed.Y - Margin.Top + before.Height;
        return (parent.Size.Width > 0 || MathF.Max(extent.Width, before.Right) == MathF.Max(extent.Width, afterRight))
            && (parent.Size.Height > 0 || MathF.Max(extent.Height, before.Bottom) == MathF.Max(extent.Height, afterBottom));
    }

    private static bool HasStableDesignAncestors(Control parent)
    {
        // Location remeasures the parent through the first explicit-size boundary. Clean owners above it only traverse.
        bool remeasure = true;
        for (Control? owner = parent; owner is not null; owner = owner._parent)
        {
            if (owner._layoutDirty || owner.IsMeasureDirty) { return false; }
            if (owner is Window window)
            {
                bool exactRoot = window.Host is { } host && !WindowFrame.NeedsRootArrangement(window, host.Configuration.Size);
                return (!remeasure && exactRoot) || window.UsesStandardDesignLayout;
            }
            if (!remeasure) { continue; }
            if (!owner.IsStockDesignPanel()) { return false; }
            remeasure = !owner.HasExplicitSize;
        }
        return false;
    }

    private bool HasStableDesignSubtree(Point? translation = null, float scale = 1, bool allowFixedItems = false,
        bool resizeItems = false)
    {
        // Moving the target also arranges its content. Application code can observe the new Location on release.
        if (!(HasStockDesignMovePaint || allowFixedItems && HasFixedItemMovePaint || resizeItems && HasFixedItemResizePaint) ||
            translation is { } shift && !FitsDesignTranslation(shift, scale)) { return false; }
        foreach (var child in Children)
        {
            if (child.Visible && !child.HasStableDesignSubtree(translation, scale)) { return false; }
        }
        return true;
    }

    // Equal-size moves can paint the settled rows and headers through the usual frame traversal.
    // Reflow and application-defined cell editors need a different projection.
    private bool HasFixedItemMovePaint => HasFixedItemPaint && this is not TableView { HasOpenCellEditor: true };

    private bool HasFixedItemResizePaint => this is ItemView { UsesStockDesignerResizeViewport: true, IsLayoutDirty: false }
        and not TableView { AllowsItemResize: false } && HasStableDesignVisuals();

    private bool HasFixedItemPaint =>
        this is ItemView { UsesStockDesignerResizeViewport: true, HasExplicitSize: true, IsLayoutDirty: false } &&
        KeepsMeasuredSize(SizeF.Empty) && HasStableDesignVisuals();

    internal bool RequiresApplicationResizeProjection => !HasStockDesignMovePaint &&
        this is not ItemView { UsesStockDesignerResizeViewport: true };

    internal bool HasStockDesignMovePaint =>
        (GetType().Assembly == typeof(Control).Assembly || IsStockDesignPanel() || IsStockDesignButton())
        && (this is not ItemView || this is VirtualItemsView { CanProjectEmptyViewport: true })
        && (this is not PaintBox paint || paint.CanProjectEmptyPaintBox) && HasStableDesignVisuals();

    internal bool IsStockDesignButton() =>
        this is Button { UsesDesignMoveButtonParts: true } &&
        ((PaintCallback)OnPaint).Method.DeclaringType == typeof(Control) &&
        ((PaintCallback)OnPaintBackground).Method.DeclaringType == typeof(Control) &&
        ((Func<SizeF, SizeF>)MeasureCore).Method.DeclaringType == typeof(Button) &&
        ((Action<SizeF>)ArrangeCore).Method.DeclaringType == typeof(Control);

    internal bool HasExactDesignMoveOrigin => !_usesScrollPlacement;

    // Location also invalidates the immediate parent. Higher measurement stops at the first fixed-size owner.
    internal Control? DesignMoveMeasureBoundary()
    {
        for (var owner = _parent; owner is not null; owner = owner._parent)
        {
            if (owner is Window || owner.HasExplicitSize) { return owner; }
        }
        return null;
    }

    internal int DesignMoveLayoutInputRevision => _layoutInputRevision;

    internal (SizeF Available, RectangleF Slot, bool Exact) DesignMoveOffer => (_lastAvailable, _lastSlot, _lastSlotExact);

    private bool HasStableDesignVisuals(DesignSurface? design = null)
    {
        if (CompositionIfAny is not { } composition) { return true; }
        var parts = composition.Parts;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Part is VisualPart visual && visual.GetType().Assembly != typeof(Control).Assembly
                && design?.IsSelectionOverlay(visual) != true) { return false; }
        }
        return true;
    }
}
