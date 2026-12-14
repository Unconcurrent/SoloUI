using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal sealed partial class DesignProjection
    {
        private static bool CanResizeStockSplit(SplitView split) =>
            split.GetType() == typeof(SplitView) && !split.HasVisualComposition && !split.DesignDivider.IsDragging;

        private SizeF MeasureSplitResize(SplitView split, SizeF available, SizeF request)
        {
            var room = split.MeasureRoom(available, split.Margin, request);
            var content = split.MeasureSplit(room, MeasureSplitMember);
            return _desired[split] = split.MeasureResult(content, split.Margin, _scale, request);
        }

        private SizeF MeasureSplitMember(Control control, SizeF offer)
        {
            // The private divider measures empty. Its thickness is assigned by the split solver.
            if (control is not SplitPane pane) { return control.DesiredSize; }
            var room = ((Control)pane).MeasureRoom(offer, pane.Margin, pane.Size);
            var padding = pane.Padding;
            var content = pane.Slot.Content is { Visible: true } child ? Measure(child, padding.Inset(room)) : SizeF.Empty;
            return _desired[pane] = ((Control)pane).MeasureResult(padding.Outset(content), pane.Margin, _scale, pane.Size);
        }

        private bool ResizesSplit(SplitView split, Rectangle bounds) => _size.HasValue && CanResizeStockSplit(split) &&
            (RequestedSize(split).HasValue || ProjectsDescendant(split) || bounds.Size != split.PhysicalBounds.Size);

        private void ArrangeSplitResize(SplitView split, Rectangle bounds)
        {
            var padding = split.Padding;
            var room = padding.Inset(LogicalSize(bounds));
            var inset = new PointF(padding.Left, padding.Top);
            var origin = ((long)bounds.X, (long)bounds.Y);
            var divider = split.DesignDivider;
            if (!split.HasVisibleSplitter)
            {
                var only = split.SingleShownPane;
                var empty = split.DesignPane(first: !ReferenceEquals(only, split.DesignPane(first: true)));
                var slot = new RectangleF(inset, SizeF.Empty);
                ArrangeSplitBody(empty, slot, origin);
                if (_valid && RecordBounds(divider, Rectangle.Empty) && only is not null)
                {
                    ArrangeSplitBody(only, new RectangleF(inset, room), origin);
                }
                return;
            }

            var placement = split.ReadPanePlacement(room, inset);
            if (!RecordBounds(divider, PhysicalRectangle(divider.ExactPlacement(placement.Divider), _scale, origin))) { return; }
            ArrangeSplitBody(split.DesignPane(first: true), placement.First, origin);
            if (_valid) { ArrangeSplitBody(split.DesignPane(first: false), placement.Second, origin); }
        }

        private void ArrangeSplitBody(SplitPane pane, RectangleF slot, (long X, long Y) origin)
        {
            var bounds = PhysicalRectangle(pane.ExactPlacement(slot), _scale, origin);
            if (!RecordBounds(pane, bounds) || pane.Slot.Content is not { Visible: true } child) { return; }
            ArrangeStretchedChild(child, pane.ContentPlacement(new RectangleF(PointF.Empty, LogicalSize(bounds))),
                (bounds.X, bounds.Y), arrangeContent: true);
        }
    }
}
