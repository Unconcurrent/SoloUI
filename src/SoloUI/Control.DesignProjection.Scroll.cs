using System.Drawing;
using SoloUI.Controls;

namespace SoloUI;

public abstract partial class Control
{
    internal static SizeF MeasureProjectedLabel(Label label, SizeF available, SizeF requested, Text.TextRenderer renderer) =>
        MeasureProjectedText(label, label.MoveText, available, requested, renderer);

    private static SizeF MeasureProjectedText(Control owner, Visuals.Text text, SizeF available, SizeF requested,
        Text.TextRenderer renderer)
    {
        var padding = owner.Padding;
        var room = owner.MeasureRoom(available, owner.Margin, requested);
        var measured = text.MeasureDesignMove(owner, renderer, padding.Inset(room).Width);
        return owner.MeasureResult(padding.Outset(measured), owner.Margin, owner.Surface?.Scale ?? 1, requested);
    }

    internal bool HasProjectedScrollResizeSlot => Parent is ScrollViewport { Parent: ScrollView owner } &&
        owner.GetType() == typeof(ScrollView) && (IsStockDesignPanel() && !HasVisualComposition ||
            this is StackPanel { CanProjectStack: true } or GroupBox { CanProjectGroup: true } or ChartControl { CanProjectChart: true } ||
            DesignProjection.CanArrangeLeaf(this) && Children.IsEmpty);

    internal sealed partial class DesignProjection
    {
        private Dictionary<ScrollBar, RectangleF>? _scrollThumbs;
        private int _projectedScrollDepth;

        private Func<SizeF, SizeF>? ResizeScrollContent(ScrollView view) => view.Content switch
        {
            null or { Visible: false } => static _ => SizeF.Empty,
            { HasProjectedScrollResizeSlot: true } child => available => Measure(child, available),
            _ => null,
        };

        private SizeF? MeasureScrollResize(ScrollView view, SizeF available, SizeF request)
        {
            if (ResizeScrollContent(view) is not { } measure) { return null; }
            var room = view.MeasureRoom(available, view.Margin, request);
            return _desired[view] = view.MeasureResult(view.MeasureView(room, measure), view.Margin, _scale, request);
        }

        private bool ArrangeScrollResize(ScrollView view, Rectangle bounds)
        {
            if (view.ReadProjectedResize(LogicalSize(bounds), ResizeScrollContent(view)) is not { } parts) { return false; }

            var origin = ((long)bounds.X, (long)bounds.Y);
            var viewport = PhysicalRectangle(parts.Viewport.ExactPlacement(parts.ViewportSlot), _scale, origin);
            var visible = LogicalSize(viewport);
            var extent = new SizeF(Math.Max(visible.Width, parts.Extent.Width), Math.Max(visible.Height, parts.Extent.Height));
            var (pixels, limit) = parts.Viewport.Scroller.ProjectGeometry(extent, visible, _scale);
            var slots = view.TrackSlots(visible, parts.ShowVertical, parts.ShowHorizontal, parts.Thickness);
            return RecordBounds(parts.Viewport, viewport) &&
                (parts.Viewport.Content is not { Visible: true } content ||
                    ArrangeScrollResizeContent(content, viewport, extent, parts.ChildDesired, pixels)) &&
                ArrangeScrollResizeTrack(parts.Vertical, parts.ShowVertical, slots.Vertical, origin, visible.Height, pixels.Y, limit.Y) &&
                ArrangeScrollResizeTrack(parts.Horizontal, parts.ShowHorizontal, slots.Horizontal, origin,
                    visible.Width, pixels.X, limit.X) &&
                RecordBounds(parts.Corner, parts.ShowVertical && parts.ShowHorizontal
                    ? PhysicalRectangle(parts.Corner.ExactPlacement(slots.Corner), _scale, origin) : Rectangle.Empty);
        }

        private bool ArrangeScrollResizeContent(Control content, Rectangle viewport, SizeF extent, SizeF childDesired,
            (long X, long Y) pixels)
        {
            var slot = new RectangleF(PointF.Empty, extent);
            var placement = content.AlignedPlacement(slot, content.HorizontalAlignment, content.VerticalAlignment,
                RequestedSize(content) ?? content.Size, childDesired);
            var edges = ScrolledEdges(placement, _scale, ((long)viewport.X, (long)viewport.Y), pixels);
            if (!TryScrolledRectangle(edges, out var bounds)) { return false; }
            if (content.HasProjectedScrollResizeSlot)
            {
                _projectedScrollDepth++;
                try
                {
                    ArrangeProjected(content, bounds, allowScrolled: true);
                    return _valid;
                }
                finally { _projectedScrollDepth--; }
            }
            if ((bounds.Size != content.PhysicalBounds.Size && content is not Label { HasStockDesignMoveLayout: true }) ||
                !RecordBounds(content, bounds, allowScrolled: true))
            {
                return false;
            }
            var shift = new Point(bounds.X - content.PhysicalBounds.X, bounds.Y - content.PhysicalBounds.Y);
            if (!content.HasStableDesignSubtree(shift, _scale)) { return false; }
            TranslateChildren(content, shift.X, shift.Y, allowScrolled: true);
            return _valid;
        }

        private bool ArrangeScrollResizeTrack(ScrollBar bar, bool shown, RectangleF slot, (long X, long Y) origin,
            float viewport, long pixels, long limit)
        {
            if (!shown) { return RecordBounds(bar, Rectangle.Empty); }
            var bounds = PhysicalRectangle(bar.ExactPlacement(slot), _scale, origin);
            if (!RecordBounds(bar, bounds)) { return false; }
            var extent = (float)Math.Min(float.MaxValue, viewport + limit / (double)_scale);
            var offset = (float)Math.Min(float.MaxValue, pixels / (double)_scale);
            _scrollThumbs ??= new(ReferenceEqualityComparer.Instance);
            _scrollThumbs.Add(bar, bar.ReadRangeThumb(extent, viewport, offset, LogicalSize(bounds)));
            return true;
        }
    }
}
