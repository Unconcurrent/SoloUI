using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal SizeF ConstrainDesignResize(SizeF size) => Constrain(size);

    internal SizeF DesignResizeSettledSize => _lastSlotExact ? ExactPlacement(_lastSlot).Size : Bounds.Size;

    internal SizeF ArrangeDesignResizeSize(SizeF size, float scale) =>
        Constrain(new SizeF(LayoutRounding.CeilingSize(size.Width, scale), LayoutRounding.CeilingSize(size.Height, scale)));

    internal void SetDesignResizeAnchor(SizeF parentSize)
    {
        if (_anchorParentSize == parentSize) { return; }
        SetAnchorParentSize(parentSize);
        DesignResizeRequestRevision = unchecked(DesignResizeRequestRevision + 1);
        Invalidate(Affects.Measure | Affects.Paint);
        _parent?.Invalidate(Affects.Measure | Affects.Paint);
    }

    internal PointF DesignResizeSettledLocation()
    {
        if (_parent is not { } parent || _surface is not { } surface || !TryDesignContent(parent, out var content)) { return Location; }
        var origin = parent.LayoutPhysicalOrigin;
        return new PointF((float)((_physicalBounds.X - origin.X) / (double)surface.Scale) - content.X,
            (float)((_physicalBounds.Y - origin.Y) / (double)surface.Scale) - content.Y);
    }

    internal sealed partial class DesignProjection
    {
        private readonly Dictionary<Control, SizeF> _desired = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Control, Rectangle> _bounds = new(ReferenceEqualityComparer.Instance);
        private readonly List<DesignMoveGeometry> _buffers = new(3);
        private DesignMoveGeometry? _published;
        private Control? _target;
        private TableView? _firstColumnTable;
        private PointF _location;
        private SizeF? _size;
        private bool _rebaseAnchor;
        private float _scale;
        private bool _valid;

        internal DesignMoveGeometry? Build(Control target, PointF location, SizeF? size = null, bool rebaseAnchor = false)
        {
            if ((size is null && target.Location == location) ||
                _preparingTableResize || FindBoundary(target, layoutResize: size.HasValue) is not { } boundary ||
                boundary.Surface is not { } surface)
            {
                return null;
            }
            return BuildLayout(target, location, size, rebaseAnchor, boundary, surface);
        }

        private DesignMoveGeometry? BuildLayout(Control target, PointF location, SizeF? size, bool rebaseAnchor,
            Control boundary, SurfaceRoot surface)
        {
            if (size is null && !StableMoveBoundary(boundary)) { return null; }

            _target = target;
            _location = location;
            _size = size;
            _rebaseAnchor = rebaseAnchor;
            _scale = surface.Scale;
            _valid = true;
            _bounds.Clear();
            _desired.Clear();
            _scrollThumbs?.Clear();
            _tabResize = null;
            _itemResize = null;
            _editorResizes?.Clear();
            _gridSeparators?.Clear();
            if (boundary is Window window)
            {
                if (!window.HasStableDesignVisuals(window.ActiveDesignSurface)) { return null; }
                var pass = new DockPass(this, window.LayoutPhysicalOrigin);
                var offer = window.MeasureRoom(window._lastAvailable, window.Margin, window.Size);
                DockAnchorLayout.Measure(window, window.ClientMeasureRoom(offer), ref pass);
                DockAnchorLayout.Arrange(window, window.ClientContentBounds, ref pass);
            }
            else
            {
                if (boundary.Parent is not { } parent) { return null; }
                Measure(boundary, boundary._lastAvailable);
                Arrange(boundary, boundary._lastSlot, parent.LayoutPhysicalOrigin);
            }
            if (!_valid || (_appendView is null && _appendStatus is null && !_bounds.ContainsKey(target)) ||
                !PrepareItemResizeContents()) { return null; }
            if (_published is null || !_published.Matches(_bounds, _scrollThumbs, _tabResize, _itemResize, _editorResizes, _gridSeparators))
            {
                _published = WritableGeometry(surface);
                _published.Update(_bounds, scrollThumbs: _scrollThumbs,
                    tabResize: _tabResize, itemResize: _itemResize, editors: _editorResizes, gridSeparators: _gridSeparators);
            }
            return _published;
        }

        private bool StableMoveBoundary(Control boundary)
        {
            foreach (var control in boundary.Children)
            {
                if (control.Visible && control != _firstColumnTable && !control.HasStableDesignSubtree()) { return false; }
            }
            return true;
        }

        private DesignMoveGeometry WritableGeometry(SurfaceRoot surface)
        {
            // The frame still needs its previous footprint. The surface can already hold the next accepted view.
            var drawn = surface.Host?.Frame.CurrentMoveGeometry;
            var pending = surface.Owner.ActiveDesignSurface?.MovePaint?.Geometry;
            var toolbox = surface.Owner.ActiveDesignSurface?.ToolboxReflowPaint?.Geometry;
            foreach (var buffer in _buffers)
            {
                if (!buffer.IsReadByCommit && !ReferenceEquals(buffer, drawn) && !ReferenceEquals(buffer, pending) &&
                    !ReferenceEquals(buffer, toolbox)) { return buffer; }
            }
            var next = new DesignMoveGeometry();
            _buffers.Add(next);
            return next;
        }

        private static Control? FindBoundary(Control target, bool toolboxReflow = false, bool layoutResize = false)
        {
            if (target.Window is not { } window || window.Host is not { } host ||
                !CanProjectTargetSlot(target, layoutResize)
                || (!toolboxReflow && !layoutResize && target._settledDock != Edges.None)) { return null; }

            Control? boundary = null;
            bool forceRoot = WindowFrame.NeedsRootArrangement(window, host.Configuration.Size);
            for (var owner = target.Parent; owner is not null; owner = owner.Parent)
            {
                if (owner.IsLayoutDirty || owner.IsMeasureDirty) { return null; }
                if (ReferenceEquals(owner, window))
                {
                    if (boundary is not null && !forceRoot) { return boundary; }
                    return window.UsesStandardDesignLayout && window._lastAvailable == host.Configuration.Size ? window : null;
                }
                if (boundary is not null && !forceRoot) { continue; }
                if (owner._usesScrollPlacement && !CanProjectScrolledMeasure(owner) ||
                    !CanProjectAncestor(owner, toolboxReflow, layoutResize)) { return null; }
                if (owner._lastSlotExact && !owner._usesScrollPlacement && owner.HasExplicitSize) { boundary ??= owner; }
            }
            return null;
        }

        private static bool CanProjectTargetSlot(Control target, bool resize) =>
            (!target._usesScrollPlacement || resize && CanProjectScrolledMeasure(target)) &&
            (target._lastSlotExact || resize && target.HasProjectedAlignedResizeSlot);

        private static bool CanProjectAncestor(Control owner, bool toolboxReflow, bool layoutResize) =>
            layoutResize ? IsProjectionOwner(owner)
                : owner._lastSlotExact && IsPlainPanel(owner) && (!toolboxReflow || owner.GetType() == typeof(Panel));

        private static bool IsPlainPanel(Control control) =>
            control.IsStockDesignPanel() && !control.HasVisualComposition;

        private SizeF? RequestedSize(Control control) => ReferenceEquals(control, _target) ? _size : null;

        private void Arrange(Control control, RectangleF slot, (long X, long Y) parentOrigin)
        {
            if (!_valid || !control.Visible) { return; }
            ArrangeProjected(control, PhysicalRectangle(control.ExactPlacement(slot), _scale, parentOrigin));
        }

        private void ArrangeProjected(Control control, Rectangle bounds, bool allowScrolled = false)
        {
            if (!RecordBounds(control, bounds, allowScrolled)) { return; }
            if (_appendView is { } view && ReferenceEquals(control, view)) { ArrangeTabAppend(view, bounds); return; }
            if (_appendStatus is { } status && ReferenceEquals(control, status)) { ArrangeStatusAppend(status, bounds); return; }
            if (control is MenuBar bar && TryArrangeMenuBar(bar, bounds)) { return; }
            if (control == _firstColumnTable) { return; }
            if (control is TabView tabs && ResizesTab(tabs)) { ArrangeTabResize(tabs, bounds); return; }
            if (control is SplitView split && ResizesSplit(split, bounds))
            {
                ArrangeSplitResize(split, bounds);
                return;
            }
            if (control is ItemView items && ArrangesStockRows(items)) { ArrangeItemResize(items, bounds); return; }
            if (control is ScrollView viewToResize && ResizesScrollView(viewToResize))
            {
                _valid = ArrangeScrollResize(viewToResize, bounds);
                return;
            }
            if (control is TextField { CanProjectEditorResize: true } field && ResizesEditor(field, bounds))
            {
                _valid = ArrangeEditorResize(field, bounds);
                return;
            }
            if (ArrangeManagedResize(control, bounds)) { return; }
            if (CanArrangeLeaf(control)) { return; }

            if (!IsPlainPanel(control))
            {
                _valid = bounds.Size == control.PhysicalBounds.Size;
                if (_valid)
                {
                    TranslateChildren(control, (long)bounds.X - control.PhysicalBounds.X, (long)bounds.Y - control.PhysicalBounds.Y);
                }
                return;
            }

            var size = new SizeF(LayoutRounding.LogicalEdge(bounds.Width, _scale), LayoutRounding.LogicalEdge(bounds.Height, _scale));
            var pass = new DockPass(this, (bounds.X, bounds.Y));
            DockAnchorLayout.Arrange(control, ((Panel)control).DockContentBounds(size), ref pass);
        }

        private bool ArrangesStockRows(ItemView items) => RequestedSize(items).HasValue && items.UsesStockDesignerResizeViewport;

        private bool ResizesScrollView(ScrollView view) =>
            _size.HasValue && (RequestedSize(view).HasValue || ProjectsDescendant(view));

        internal static bool CanArrangeLeaf(Control control) =>
            control is Label { HasStockDesignMoveLayout: true } or Label { HasStockStatusSegmentLayout: true }
                or TextBox { HasStockDesignMoveLayout: true } or LinkLabel or ScrollBar { CanProjectStandaloneBar: true }
                or Slider { CanProjectResize: true } or ChoiceControl { CanProjectChoice: true }
                or VirtualItemsView { CanProjectEmptyViewport: true } or CaptionButton ||
            control.IsStockDesignButton() || control.CanProjectComposedLeaf;

        private bool RecordBounds(Control control, Rectangle bounds, bool allowScrolled = false)
        {
            var old = control.PhysicalBounds;
            // Preserve the existing paint path for wide scrolled coordinates and other unsupported geometry.
            _valid = _valid && (allowScrolled || _projectedScrollDepth != 0 || !control._usesScrollPlacement) &&
                bounds.Width >= 0 && bounds.Height >= 0
                && CanProjectChangedBounds(control, old, bounds) && (long)bounds.X - old.X is >= int.MinValue and <= int.MaxValue
                && (long)bounds.Y - old.Y is >= int.MinValue and <= int.MaxValue;
            if (_valid && (bounds != old || RequestedSize(control) is not null)) { _bounds[control] = bounds; }
            return _valid;
        }

        private bool CanProjectChangedBounds(Control control, Rectangle old, Rectangle bounds) =>
            _size is null || bounds == old || control.HasStockDesignMovePaint ||
            RequestedSize(control).HasValue && control.HasFixedItemResizePaint ||
            bounds.Size == old.Size && control.HasFixedItemMovePaint;

        private void TranslateChildren(Control control, long dx, long dy, bool allowScrolled = false)
        {
            if (dx == 0 && dy == 0) { return; }
            foreach (var child in control.Children)
            {
                if (!child.Visible) { continue; }
                var old = child.PhysicalBounds;
                long x = old.X + dx;
                long y = old.Y + dy;
                if (x < int.MinValue || y < int.MinValue || x + old.Width > int.MaxValue || y + old.Height > int.MaxValue)
                {
                    _valid = false;
                    return;
                }
                if (!RecordBounds(child, new Rectangle((int)x, (int)y, old.Width, old.Height), allowScrolled)) { return; }
                TranslateChildren(child, dx, dy, allowScrolled);
                if (!_valid) { return; }
            }
        }

        private readonly struct DockPass(DesignProjection projection, (long X, long Y) origin) : DockAnchorLayout.IPass
        {
            public SizeF Measure(Control control, SizeF available) => projection.Measure(control, available);

            public bool UsesWidthDependentHeight(Control control)
            {
                if ((projection.RequestedSize(control) ?? control.Size).Height > 0 || !control.HasWidthDependentHeight)
                {
                    return false;
                }

                if (projection._size.HasValue && SupportsResponsiveProjection(control)) { return true; }

                // A responsive ancestor can depend on the target's changed offer or placement.
                for (var ancestor = projection._target?.Parent; ancestor is not null; ancestor = ancestor.Parent)
                {
                    if (!ReferenceEquals(ancestor, control)) { continue; }
                    projection._valid = false;
                    return false;
                }

                return true;
            }

            public float HeightForWidth(Control control, float x, float width, float height) => projection._size.HasValue
                ? projection.ProjectedExactHeight(control, x, width, height) : control.HeightForSlotWidth(x, width, height);

            public SizeF DesiredSize(Control control) => projection.ProjectedDesiredSize(control);
            public void Arrange(Control control, RectangleF slot, Edges? dock) => projection.Arrange(control, slot, origin);
            public void RecordAnchorSize(Control control, SizeF size) { }

            public RectangleF AnchorPlacement(Control control, out SizeF parentSize)
            {
                var placement = control.AnchorPlacement(out parentSize);
                var desired = DesiredSize(control);
                placement.Size = desired;
                if (ReferenceEquals(control, projection._target))
                {
                    if (projection._rebaseAnchor || control.Location != projection._location) { parentSize = SizeF.Empty; }
                    placement.Location = new PointF(projection._location.X - control.Margin.Left,
                        projection._location.Y - control.Margin.Top);
                }
                return placement;
            }
        }
    }
}
