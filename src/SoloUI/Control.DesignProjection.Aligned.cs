using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal bool HasProjectedAlignedResizeSlot => HasProjectedScrollResizeSlot || HasProjectedToolbarResizeSlot ||
        !_lastSlotExact && !_usesScrollPlacement &&
        Parent is StackPanel { CanProjectStack: true } or Grid { CanProjectTracks: true } or IGridCell
            or GroupBox { CanProjectGroup: true } or StatusBar { CanProjectStatus: true }
            or TitleBar { CanProjectCaption: true } or TabPage or SplitPane &&
        this is not IGridCell;

    internal bool HasProjectedToolbarResizeSlot => _lastSlotExact && !_usesScrollPlacement &&
        Parent is Toolbar { CanProjectToolbar: true } toolbar && toolbar.Controls.Contains(this) && this is not Toolbar.Spacer;

    internal SizeF ReadDesignResizeSlotLimits()
    {
        var unbounded = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
        if (!HasProjectedAlignedResizeSlot) { return unbounded; }
        var room = Margin.Inset(_lastSlot.Size);
        return Parent switch
        {
            StackPanel { Orientation: Orientation.Vertical } stack => new(
                stack.HasIndependentDesignExtent(horizontal: true) ? room.Width : unbounded.Width, unbounded.Height),
            StackPanel stack => new(unbounded.Width,
                stack.HasIndependentDesignExtent(horizontal: false) ? room.Height : unbounded.Height),
            GroupBox or TitleBar => IndependentSlotLimits(Parent, room),
            TabPage { Parent: TabView tabs } => IndependentSlotLimits(tabs, room),
            SplitPane { Parent: SplitView split } => IndependentSlotLimits(split, room),
            Toolbar toolbar => new(toolbar.Padding.Inset(toolbar.Bounds.Size).Width, toolbar.Bounds.Height),
            IGridCell when Parent.Parent is Grid grid => grid.ReadDesignTrackLimits(Parent, room),
            Grid direct => direct.ReadDesignTrackLimits(this, room),
            _ => unbounded,
        };
    }

    internal bool HasIndependentDesignExtent(bool horizontal)
    {
        if (this is Window || (horizontal ? Size.Width : Size.Height) > 0) { return true; }
        if (_lastSlotExact && _settledDock is { } dock && Parent is { } owner &&
            (dock == Edges.Fill || (horizontal ? dock is Edges.Top or Edges.Bottom : dock is Edges.Left or Edges.Right)))
        {
            return owner.HasIndependentDesignExtent(horizontal);
        }
        return false;
    }

    private static SizeF IndependentSlotLimits(Control owner, SizeF room) =>
        new(owner.HasIndependentDesignExtent(horizontal: true) ? room.Width : float.PositiveInfinity,
            owner.HasIndependentDesignExtent(horizontal: false) ? room.Height : float.PositiveInfinity);

    internal sealed partial class DesignProjection
    {
        private static bool IsProjectionOwner(Control control) =>
            IsPlainPanel(control) || control is StackPanel { CanProjectStack: true } or Grid { CanProjectTracks: true }
                or IGridCell or GroupBox { CanProjectGroup: true } or StatusBar { CanProjectStatus: true }
                or ScrollViewport { Parent: ScrollView } or ScrollView or TitleBar { CanProjectCaption: true }
                or Toolbar { CanProjectToolbar: true } or SplitPane ||
            control is SplitView split && CanResizeStockSplit(split) ||
            control is TabPage page && IsStockTabPage(page) || control is TabView tabs && CanResizeStockTabs(tabs);

        private bool ProjectsDescendant(Control control)
        {
            for (var current = _target?.Parent; current is not null; current = current.Parent)
            {
                if (control == current) { return true; }
            }
            return false;
        }

        private SizeF MeasureStack(StackPanel stack, SizeF available, SizeF size)
        {
            var margin = stack.Margin;
            var room = stack.MeasureRoom(available, margin, size);
            var pass = new ProjectedStackLayout(this, default);
            var content = stack.MeasureStack(room, ref pass, out _);
            return _desired[stack] = stack.MeasureResult(content, margin, _scale, size);
        }

        private SizeF ProjectedDesiredSize(Control control) => _desired.GetValueOrDefault(control, control.DesiredSize);

        private SizeF MeasureToolbarResize(Toolbar toolbar, SizeF available, SizeF request)
        {
            var room = toolbar.MeasureRoom(available, toolbar.Margin, request);
            var desired = toolbar.MeasureToolbar(room, MeasureGridChild, ProjectedDesiredSize);
            return _desired[toolbar] = toolbar.MeasureResult(desired, toolbar.Margin, _scale, request);
        }

        private bool ArrangeManagedResize(Control control, Rectangle bounds)
        {
            if (_size is null) { return false; }
            if (control is StackPanel { CanProjectStack: true } stack &&
                (RequestedSize(stack).HasValue || ProjectsDescendant(stack) || bounds.Size != stack.PhysicalBounds.Size))
            {
                ArrangeProjectedStack(stack, bounds);
                return true;
            }
            if (control is Toolbar { CanProjectToolbar: true } toolbar)
            {
                toolbar.ArrangeToolbar(LogicalSize(bounds), (child, slot) => Arrange(child, slot, (bounds.X, bounds.Y)),
                    ProjectedDesiredSize);
                return true;
            }
            if (control is GroupBox { CanProjectGroup: true } group)
            {
                if (group.Content is { } content)
                {
                    ArrangeProjectedAligned(content, group.ContentArea(LogicalSize(bounds)), (bounds.X, bounds.Y),
                        Alignment.Stretch, Alignment.Stretch);
                }
                return true;
            }
            if (control is StatusBar { CanProjectStatus: true } status)
            {
                ArrangeStatusResize(status, bounds);
                return true;
            }
            if (control is TitleBar { CanProjectCaption: true } caption)
            {
                var origin = ((long)bounds.X, (long)bounds.Y);
                var slot = caption.ArrangeCaption(LogicalSize(bounds), (child, box) => Arrange(child, box, origin));
                if (caption.Content is { } content)
                {
                    ArrangeProjectedAligned(content, slot, origin, Alignment.Stretch, Alignment.Stretch);
                }
                return true;
            }
            if (control is ChartControl { CanProjectChart: true } chart)
            {
                var origin = ((long)bounds.X, (long)bounds.Y);
                chart.ArrangeResizeLegend(LogicalSize(bounds), (child, slot) =>
                    ArrangeProjectedAligned(child, slot, origin, Alignment.Stretch, Alignment.Stretch));
                return true;
            }
            return ArrangeGridMember(control, bounds);
        }

        private void ArrangeProjectedStack(StackPanel stack, Rectangle bounds)
        {
            var pass = new ProjectedStackLayout(this, (bounds.X, bounds.Y));
            stack.ArrangeStack(LogicalSize(bounds), ref pass);
        }

        private void ArrangeProjectedAligned(Control child, RectangleF slot, (long X, long Y) origin,
            Alignment? horizontal = null, Alignment? vertical = null)
        {
            if (!_valid || !child.Visible) { return; }
            var desired = _desired.GetValueOrDefault(child, child.DesiredSize);
            var requested = RequestedSize(child) ?? child.Size;
            var h = horizontal ?? child.HorizontalAlignment;
            var v = vertical ?? child.VerticalAlignment;
            if (v != Alignment.Stretch) { desired.Height = ProjectedAlignedHeight(child, slot.X, slot.Width, desired, h); }
            var placement = child.AlignedPlacement(slot, h, v, requested, desired);
            ArrangeProjected(child, PhysicalRectangle(placement, _scale, origin));
        }

        private float ProjectedAlignedHeight(Control child, float x, float width, SizeF desired, Alignment alignment)
        {
            var request = RequestedSize(child) ?? child.Size;
            if (request.Height > 0 || !child.HasWidthDependentHeight || !float.IsFinite(width)) { return desired.Height; }
            var slot = new RectangleF(x, 0, width, 0);
            var placement = child.AlignedPlacement(slot, alignment, Alignment.Start, request, desired);
            return _size.HasValue ? ProjectedResponsiveHeight(child, ResponsiveWidth(placement, _scale), desired.Height)
                : child.HeightForPlacement(placement, desired.Height);
        }

        private readonly struct ProjectedStackLayout(DesignProjection projection, (long X, long Y) origin) : StackPanel.IStackLayoutPass
        {
            public SizeF Measure(Control child, SizeF available) => projection._desired[child] = projection.Measure(child, available);
            public SizeF DesiredSize(Control child) => projection._desired.GetValueOrDefault(child, child.DesiredSize);
            public bool DependsOnWidth(Control child) =>
                child.HasWidthDependentHeight && (projection.RequestedSize(child) ?? child.Size).Height <= 0;
            public float HeightForWidth(Control child, float x, float width, SizeF desired, Alignment? alignment) =>
                projection.ProjectedAlignedHeight(child, x, width, desired, alignment ?? child.HorizontalAlignment);
            public void Arrange(Control child, RectangleF slot, Alignment? horizontal, Alignment? vertical) =>
                projection.ArrangeProjectedAligned(child, slot, origin, horizontal, vertical);
        }
    }
}
