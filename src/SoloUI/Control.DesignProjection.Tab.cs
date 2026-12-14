using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private TabView? _appendView;
        private float _appendWidth;
        private SizeF _appendBandDesired, _appendTrailingDesired;
        private Rectangle _appendStrip, _appendBody;
        private TabResizePaint? _tabResize;

        internal TabToolboxProjection? BuildTabAppend(TabView view, string caption)
        {
            if (view.GetType() != typeof(TabView) || view.HasVisualComposition ||
                view.SelectedPage is { } selected && !IsStockTabPage(selected) ||
                FindBoundary(view, toolboxReflow: true) is not Panel { Surface: { } surface } boundary)
            {
                return null;
            }

            var strip = view.DesignTabStrip;
            _appendView = view;
            _appendWidth = strip.ProspectiveWidth(caption);
            try
            {
                var geometry = BuildLayout(view, view.Location, null, rebaseAnchor: false, boundary, surface);
                if (geometry is null ||
                    strip.ProjectAppend(_appendWidth, _appendStrip, _appendBody, geometry.Clip(view), _scale) is not { } shape)
                {
                    return null;
                }
                return shape with { Reflow = geometry };
            }
            finally { _appendView = null; }
        }

        private static bool IsStockTabPage(TabPage page) =>
            page.GetType() == typeof(TabPage) && page.Visible && !page.HasVisualComposition;

        private SizeF MeasureTabAppend(TabView view, SizeF available)
        {
            var room = view.Padding.Inset(view.MeasureRoom(available, view.Margin, view.Size));
            _appendTrailingDesired = MeasureTabTrailing(view, room.Width);
            _appendBandDesired = view.MeasureBand(_appendWidth, room.Width, _appendTrailingDesired);
            var pageOffer = new SizeF(room.Width, Math.Max(0, room.Height - _appendBandDesired.Height));
            var pageSize = view.SelectedPage is { } page ? MeasureTabPage(page, pageOffer) : SizeF.Empty;
            return _desired[view] = view.MeasureResult(view.MeasurePageAndStrip(_appendBandDesired, pageSize),
                view.Margin, _scale, view.Size);
        }

        private bool ResizesTab(TabView view) =>
            _size.HasValue && (RequestedSize(view).HasValue || ProjectsDescendant(view));

        private static bool CanResizeStockTabs(TabView view) =>
            view.GetType() == typeof(TabView) && !view.HasVisualComposition && view.DesignTabStrip.HasSettledResizeHeaders &&
            (view.SelectedPage is not { } page || IsStockTabPage(page));

        private SizeF MeasureTabResize(TabView view, SizeF available, SizeF request)
        {
            var room = view.Padding.Inset(view.MeasureRoom(available, view.Margin, request));
            var strip = view.DesignTabStrip;
            var trailing = MeasureTabTrailing(view, room.Width);
            var desired = view.MeasureBand(strip.ResizeHeaderWidth, room.Width, trailing);
            _desired[strip] = desired;
            var offer = new SizeF(room.Width, Math.Max(0, room.Height - desired.Height));
            var page = view.SelectedPage is { } selected ? MeasureTabPage(selected, offer) : SizeF.Empty;
            return _desired[view] = view.MeasureResult(view.MeasurePageAndStrip(desired, page), view.Margin, _scale, request);
        }

        private void ArrangeTabResize(TabView view, Rectangle bounds)
        {
            var strip = view.DesignTabStrip;
            var desired = _desired[strip];
            var trailing = _desired.GetValueOrDefault(view.DesignTrailingBand);
            var (stripSlot, body, trailingSlot) = view.TabSlots(LogicalSize(bounds), desired.Height, trailing.Width);
            var origin = ((long)bounds.X, (long)bounds.Y);
            var device = PhysicalRectangle(stripSlot, _scale, origin);
            if (!RecordBounds(strip, device)) { return; }
            _tabResize = new(strip, strip.ProjectResizeOffset(LogicalSize(device), _scale));
            ArrangeTabTrailing(view, trailingSlot, origin);
            if (!_valid) { return; }
            if (view.SelectedPage is not { } page) { return; }
            ArrangeTabPageBody(page, body, origin);
        }

        private SizeF MeasureTabPage(TabPage page, SizeF available)
        {
            var padding = page.Padding;
            var room = padding.Inset(page.MeasureRoom(available, page.Margin, page.Size));
            var content = page.Content is { } child ? Measure(child, room) : SizeF.Empty;
            return _desired[page] = page.MeasureResult(padding.Outset(content), page.Margin, _scale, page.Size);
        }

        private void ArrangeTabAppend(TabView view, Rectangle bounds)
        {
            var (strip, body, trailing) =
                view.TabSlots(LogicalSize(bounds), _appendBandDesired.Height, _appendTrailingDesired.Width, _appendWidth);
            var origin = ((long)bounds.X, (long)bounds.Y);
            _appendStrip = PhysicalRectangle(strip, _scale, origin);
            if (!RecordBounds(view.DesignTabStrip, _appendStrip)) { return; }
            ArrangeTabTrailing(view, trailing, origin);
            if (!_valid) { return; }
            if (view.SelectedPage is not { } page)
            {
                _appendBody = PhysicalRectangle(body, _scale, origin);
                return;
            }
            _appendBody = ArrangeTabPageBody(page, body, origin);
        }

        private SizeF MeasureTabTrailing(TabView view, float width)
        {
            if (view.TrailingContent is not { Visible: true } child) { return SizeF.Empty; }
            var desired = Measure(child, TabView.TabBandOffer(width));
            return _desired[view.DesignTrailingBand] = desired;
        }

        private void ArrangeTabTrailing(TabView view, RectangleF slot, (long X, long Y) parentOrigin)
        {
            if (!_valid || view.TrailingContent is not { Visible: true } child) { return; }
            var band = view.DesignTrailingBand;
            var bounds = PhysicalRectangle(slot, _scale, parentOrigin);
            if (bounds.Size != band.PhysicalBounds.Size)
            {
                _valid = false;
                return;
            }
            if (!RecordBounds(band, bounds)) { return; }
            var childSlot = new RectangleF(PointF.Empty, LogicalSize(bounds));
            var desired = _desired.GetValueOrDefault(child, child.DesiredSize);
            var placement = child.AlignedPlacement(childSlot, Alignment.Stretch, Alignment.Center, child.Size, desired);
            ArrangeProjected(child, PhysicalRectangle(placement, _scale, (bounds.X, bounds.Y)));
        }

        private Rectangle ArrangeTabPageBody(TabPage page, RectangleF body, (long X, long Y) origin)
        {
            var bounds = ArrangeStretchedChild(page, body, origin, arrangeContent: false);
            if (_valid && page.Content is { Visible: true } child)
            {
                ArrangeStretchedChild(child, page.ContentSlot(LogicalSize(bounds)), (bounds.X, bounds.Y), arrangeContent: true);
            }
            return bounds;
        }

        private Rectangle ArrangeStretchedChild(Control child, RectangleF slot, (long X, long Y) origin, bool arrangeContent)
        {
            var desired = _desired.GetValueOrDefault(child, child.DesiredSize);
            var placement = child.AlignedPlacement(slot, Alignment.Stretch, Alignment.Stretch, RequestedSize(child) ?? child.Size, desired);
            var bounds = PhysicalRectangle(placement, _scale, origin);
            if (arrangeContent) { ArrangeProjected(child, bounds); }
            else { RecordBounds(child, bounds); }
            return bounds;
        }

        private SizeF LogicalSize(Rectangle device) =>
            new(LayoutRounding.LogicalEdge(device.Width, _scale), LayoutRounding.LogicalEdge(device.Height, _scale));
    }
}
