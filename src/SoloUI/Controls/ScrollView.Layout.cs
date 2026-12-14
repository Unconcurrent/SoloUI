using System.Drawing;

namespace SoloUI.Controls;

/// <content>Layout: deciding the scroll bars, the viewport and extent, and placing the content at the scroll offset.</content>
public partial class ScrollView
{
    /// <summary>Measures the content within the room along axes that do not scroll and without limit along those that do.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The content's size plus the shown bars, at most the room along scrolling axes.</returns>
    protected override SizeF MeasureCore(SizeF available) => MeasureView(available);

    internal SizeF MeasureView(SizeF available, Func<SizeF, SizeF>? projectContent = null)
    {
        var padding = Padding;
        var horizontal = (double)padding.Left + padding.Right;
        var vertical = (double)padding.Top + padding.Bottom;
        var room = new SizeF((float)Math.Max(0, available.Width - horizontal), (float)Math.Max(0, available.Height - vertical));
        var thickness = Metrics.ScrollBarSize;
        var (showVertical, showHorizontal, desired) = projectContent is null ? DecideBars(room) : Project(room, thickness, projectContent);
        var width = (double)desired.Width + (showVertical ? thickness : 0);
        var height = (double)desired.Height + (showHorizontal ? thickness : 0);
        if (_horizontalScroll != ScrollMode.Disabled && float.IsFinite(room.Width))
        {
            width = Math.Min(width, room.Width);
        }

        if (_verticalScroll != ScrollMode.Disabled && float.IsFinite(room.Height))
        {
            height = Math.Min(height, room.Height);
        }

        return new SizeF((float)Math.Min(float.MaxValue, width + horizontal), (float)Math.Min(float.MaxValue, height + vertical));
    }

    /// <summary>Places the viewport, the bars and the corner, and the content at the scroll offset.</summary>
    /// <param name="size">The scroll view's size.</param>
    /// <remarks>
    /// Limits come from the arranged viewport and content edges in physical pixels, so at any scale the largest offset
    /// still covers the viewport to its last pixel. An offset the new layout clamps is reported like any other change.
    /// </remarks>
    protected override void ArrangeCore(SizeF size)
    {
        var padding = Padding;
        var room = new SizeF(MathF.Max(0, size.Width - padding.Horizontal), MathF.Max(0, size.Height - padding.Vertical));
        var (showVertical, showHorizontal, desired) = DecideBars(room);
        var thickness = Metrics.ScrollBarSize;
        var view = Viewport(room, showVertical, showHorizontal, thickness);
        _viewport.SetLayoutExtent(LayoutExtent(desired));
        _viewport.ArrangeExact(new RectangleF(padding.Left, padding.Top, view.Width, view.Height));
        var viewport = _viewport.Bounds.Size;
        _verticalBar.Visible = showVertical;
        _horizontalBar.Visible = showHorizontal;
        _corner.Visible = showVertical && showHorizontal;
        var slots = TrackSlots(viewport, showVertical, showHorizontal, thickness);
        _verticalBar.ArrangeExact(slots.Vertical);
        _horizontalBar.ArrangeExact(slots.Horizontal);
        _corner.ArrangeExact(slots.Corner);
    }

    internal (RectangleF Vertical, RectangleF Horizontal, RectangleF Corner) TrackSlots(
        SizeF viewport, bool showVertical, bool showHorizontal, float thickness)
    {
        var padding = Padding;
        var right = padding.Left + viewport.Width;
        var bottom = padding.Top + viewport.Height;
        var corner = showVertical && showHorizontal ? thickness : 0;
        return (new(right, padding.Top, showVertical ? thickness : 0, viewport.Height),
            new(padding.Left, bottom, viewport.Width, showHorizontal ? thickness : 0), new(right, bottom, corner, corner));
    }

    private ResizeLabel? ResponsiveResizeLabel =>
        _horizontalScroll == ScrollMode.Disabled && Content is Label { HasStockDesignMoveLayout: true } label &&
        label.Surface?.TextRenderer is { } renderer ? new(label, renderer) : null;

    internal bool CanProjectScrollResize =>
        GetType() == typeof(ScrollView) && (Content is null or { Visible: false } ||
            Content is { IsLayoutDirty: false, IsMeasureDirty: false } content &&
            (content.HasExplicitSize || ResponsiveResizeLabel is not null));

    internal ProjectedResize? ReadProjectedResize(SizeF size, Func<SizeF, SizeF>? projectContent = null)
    {
        if (!CanProjectScrollResize && projectContent is null) { return null; }
        if (Content is not { Visible: true }) { projectContent = static _ => SizeF.Empty; }
        var padding = Padding;
        var room = new SizeF(MathF.Max(0, size.Width - padding.Horizontal), MathF.Max(0, size.Height - padding.Vertical));
        var thickness = Metrics.ScrollBarSize;
        var label = ResponsiveResizeLabel;
        var (vertical, horizontal, desired, child) = Decide(room, thickness,
            projectContent is null && label is null ? Content?.DesiredSize : null, label, projectContent);
        var viewport = Viewport(room, vertical, horizontal, thickness);
        return new(_viewport, _verticalBar, _horizontalBar, _corner, vertical, horizontal,
            new RectangleF(padding.Left, padding.Top, viewport.Width, viewport.Height), LayoutExtent(desired), child, thickness);
    }

    private readonly record struct ResizeLabel(Label Label, Text.TextRenderer Renderer);

    private SizeF LayoutExtent(SizeF desired) => new(_horizontalScroll == ScrollMode.Disabled ? 0 : desired.Width,
        _verticalScroll == ScrollMode.Disabled ? 0 : desired.Height);

    internal readonly record struct ProjectedResize(ScrollViewport Viewport, ScrollBar Vertical, ScrollBar Horizontal,
        ScrollCorner Corner, bool ShowVertical, bool ShowHorizontal, RectangleF ViewportSlot, SizeF Extent,
        SizeF ChildDesired, float Thickness);

    private static SizeF Viewport(SizeF room, bool showVertical, bool showHorizontal, float thickness) => new(
        MathF.Max(0, room.Width - (showVertical ? thickness : 0)), MathF.Max(0, room.Height - (showHorizontal ? thickness : 0)));

    // Section 12: bars set to Always show, Auto ones show once the content overflows. The content is measured at most twice,
    // and a bar shown is never hidden again in the same pass, so a bar that removes the other's need cannot oscillate.
    // The decision stands while the room and the content's measure are unchanged, so a frame that only scrolls measures
    // the content once, at the decided viewport, which its own measure cache answers.
    private (bool Vertical, bool Horizontal, SizeF Desired) DecideBars(SizeF room)
    {
        var thickness = Metrics.ScrollBarSize;
        if (_hasDecision && room == _decidedRoom && !_viewport.IsMeasureDirty)
        {
            return (_decidedVertical, _decidedHorizontal, MeasureContent(Viewport(room, _decidedVertical, _decidedHorizontal, thickness)));
        }

        var decided = Decide(room, thickness);
        _hasDecision = true;
        _decidedRoom = room;
        (_decidedVertical, _decidedHorizontal) = (decided.Vertical, decided.Horizontal);
        return (decided.Vertical, decided.Horizontal, decided.Desired);
    }

    private (bool Vertical, bool Horizontal, SizeF Desired) Project(SizeF room, float thickness, Func<SizeF, SizeF> measure)
    {
        var result = Decide(room, thickness, projectContent: measure);
        return (result.Vertical, result.Horizontal, result.Desired);
    }

    private (bool Vertical, bool Horizontal, SizeF Desired, SizeF Child) Decide(SizeF room, float thickness,
        SizeF? fixedContent = null, ResizeLabel? responsive = null, Func<SizeF, SizeF>? projectContent = null)
    {
        var showVertical = _verticalScroll == ScrollMode.Always;
        var showHorizontal = _horizontalScroll == ScrollMode.Always;
        var desired = MeasureDecisionContent(Viewport(room, showVertical, showHorizontal, thickness),
            fixedContent, responsive, projectContent, out var child);
        for (var pass = 0; pass < 2; pass++)
        {
            var view = Viewport(room, showVertical, showHorizontal, thickness);
            var needVertical = _verticalScroll == ScrollMode.Auto && !showVertical && desired.Height > view.Height;
            var needHorizontal = _horizontalScroll == ScrollMode.Auto && !showHorizontal && desired.Width > view.Width;
            if (!needVertical && !needHorizontal)
            {
                break;
            }

            showVertical |= needVertical;
            showHorizontal |= needHorizontal;
            if (pass == 0)
            {
                desired = MeasureDecisionContent(Viewport(room, showVertical, showHorizontal, thickness),
                    fixedContent, responsive, projectContent, out child);
            }
        }

        return (showVertical, showHorizontal, desired, child);
    }

    // Unbounded along axes that scroll, the viewport along the others.
    private SizeF ContentOffer(SizeF view) => new(
        _horizontalScroll == ScrollMode.Disabled ? view.Width : float.PositiveInfinity,
        _verticalScroll == ScrollMode.Disabled ? view.Height : float.PositiveInfinity);

    private SizeF MeasureContent(SizeF view) => _viewport.Measure(ContentOffer(view));

    private SizeF MeasureDecisionContent(SizeF view, SizeF? fixedContent, ResizeLabel? responsive,
        Func<SizeF, SizeF>? projectContent, out SizeF child)
    {
        child = fixedContent.GetValueOrDefault();
        if (fixedContent.HasValue) { return child; }
        if (projectContent is null && responsive is null) { return MeasureContent(view); }
        var offer = ContentOffer(view);
        var childOffer = _viewport.ContentMeasureOffer(offer);
        if (projectContent is not null) { child = projectContent(childOffer); }
        else if (responsive is { } label)
        {
            child = MeasureProjectedLabel(label.Label, childOffer, label.Label.Size, label.Renderer);
        }
        return ScrollViewport.ConstrainContentMeasure(offer, child);
    }
}

/// <summary>The square between two shown scroll bars.</summary>
internal sealed class ScrollCorner : Control
{
    protected override Color DefaultBackColor(Theme theme) => theme.Background;
}
