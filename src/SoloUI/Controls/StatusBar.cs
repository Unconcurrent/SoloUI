// Design: StatusBar.
// Look: StatusBarHeight high, Card fill, 1 px Border line at the top, ButtonPadding left and right, segments 16 apart,
//   text SmallFont MutedForeground with ellipsis. Segments can align to the end, as for a version or connection state.
//   SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Feel: Segment text is selectable display text; a segment may carry a tooltip.

using System.Drawing;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>A compact status strip containing real controls, with trailing segments anchored at the end.</summary>
public partial class StatusBar : Control
{
    private const float _segmentGap = 16;
    private readonly ControlCollection _controls;
    private readonly PreparedLine _topEdge;

    /// <summary>Gets the immutable design table for the strip's real ordered controls.</summary>
    public static new DesignTable<StatusBar> DesignInfo { get; } =
        DesignTable.Extend<StatusBar>(Control.DesignInfo, static () => new StatusBar())
            .Collection<Control>(nameof(Controls), static bar => bar.Controls,
            static (owner, index, item) => owner.Controls.Insert(index, item),
            static (owner, index) => owner.Controls.RemoveAt(index))
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty status strip using the current theme's height and padding.</summary>
    public StatusBar()
    {
        _controls = new(this);
        _topEdge = new(ResolveTopEdge);
        Composition.Add(_topEdge, CompositionLayer.Overlay);
    }

    /// <summary>Gets the editable ordered content, normally StatusBarSegment controls.</summary>
    /// <remarks>Set a child's HorizontalAlignment to End for a trailing segment, or Stretch to share spare width.</remarks>
    public ControlCollection Controls
    {
        get => _controls;
        init => _controls.MoveFrom(value);
    }

    /// <summary>Uses Card for the strip background.</summary>
    protected override Color DefaultBackColor(Theme theme) => theme.Card;

    /// <summary>Uses MutedForeground for status text.</summary>
    protected override Color DefaultForeColor(Theme theme) => theme.MutedForeground;

    /// <summary>Uses the current small font unless an explicit font is inherited.</summary>
    protected override Font? DefaultFont(Theme theme) => theme.SmallFont;

    /// <summary>Uses themed horizontal status padding.</summary>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => new(metrics.ButtonPadding, 0);

    /// <summary>Measures the actual child content and the theme status height.</summary>
    protected override SizeF MeasureCore(SizeF available) => MeasureSegments(available);

    internal SizeF MeasureSegments(SizeF available, Func<Control, SizeF, SizeF>? project = null, Control? append = null)
    {
        Thickness padding = Padding;
        SizeF room = new(Math.Max(0, available.Width - padding.Horizontal), Math.Max(0, available.Height - padding.Vertical));
        double width = 0;
        float height = EffectiveTheme.Metrics.StatusBarHeight;
        int count = 0;
        foreach (Control child in _controls)
        {
            if (!child.Visible) { continue; }
            var desired = MeasureSegment(child, room, project);
            width += desired.Width;
            height = Math.Max(height, desired.Height + padding.Vertical);
            count++;
        }
        if (append is not null)
        {
            var desired = MeasureSegment(append, room, project);
            width += desired.Width;
            height = Math.Max(height, desired.Height + padding.Vertical);
            count++;
        }
        if (count > 1) { width += (count - 1) * _segmentGap; }
        return new((float)Math.Min(float.MaxValue, width + padding.Horizontal), height);
    }

    private static SizeF MeasureSegment(Control child, SizeF room, Func<Control, SizeF, SizeF>? project)
    {
        if (project is not null) { return project(child, room); }
        child.Measure(room);
        return child.DesiredSize;
    }

    /// <summary>Preserves trailing content first and fits leading and flexible segments in the remaining width.</summary>
    protected override void ArrangeCore(SizeF size) => ArrangeSegments(size);

    internal bool CanProjectStatus => GetType() == typeof(StatusBar) && HasStockAppendLayout;

    internal void PaintResizeEdge(in PaintContext context, RectangleF bounds) => _topEdge.PaintProjected(context, bounds);

    internal void ArrangeSegments(SizeF size, Func<Control, SizeF>? measure = null, Action<Control, RectangleF>? arrange = null)
    {
        Thickness padding = Padding;
        float left = padding.Left;
        float right = Math.Max(left, size.Width - padding.Right);
        float height = Math.Max(0, size.Height - padding.Vertical);
        for (int i = _controls.Count - 1; i >= 0; i--)
        {
            Control child = _controls[i];
            if (!child.Visible || child.HorizontalAlignment != Alignment.End) { continue; }
            Place(child, TrailingSlot(Desired(child).Width, padding.Top, height, left, ref right));
        }
        foreach (Control child in _controls)
        {
            if (!child.Visible || child.HorizontalAlignment != Alignment.Start) { continue; }
            Place(child, LeadingSlot(Desired(child).Width, padding.Top, height, ref left, right));
        }
        int flexible = 0;
        double fixedWidth = 0;
        int count = 0;
        foreach (Control child in _controls)
        {
            if (!child.Visible || child.HorizontalAlignment is Alignment.Start or Alignment.End) { continue; }
            if (child.HorizontalAlignment == Alignment.Stretch) { flexible++; }
            else { fixedWidth += Desired(child).Width; }
            count++;
        }
        double gaps = Math.Max(0, count - 1) * _segmentGap;
        double room = Math.Max(0, right - left - gaps);
        float share = flexible == 0 ? 0 : (float)Math.Max(0, (room - fixedWidth) / flexible);
        if (flexible == 0) { left += (float)Math.Max(0, (right - left - fixedWidth - gaps) / 2); }
        foreach (Control child in _controls)
        {
            if (!child.Visible || child.HorizontalAlignment is Alignment.Start or Alignment.End) { continue; }
            float width = Math.Min(right - left, child.HorizontalAlignment == Alignment.Stretch ? share : Desired(child).Width);
            Place(child, new(left, padding.Top, width, height));
            left = Math.Min(right, left + width + _segmentGap);
        }

        SizeF Desired(Control child) => measure?.Invoke(child) ?? child.DesiredSize;

        void Place(Control child, RectangleF slot)
        {
            if (arrange is not null) { arrange(child, slot); }
            else { child.Arrange(slot); }
        }
    }

    private static RectangleF TrailingSlot(float desired, float top, float height, float left, ref float right)
    {
        float width = Math.Min(desired, right - left);
        right -= width;
        var slot = new RectangleF(right, top, width, height);
        right = Math.Max(left, right - _segmentGap);
        return slot;
    }

    private static RectangleF LeadingSlot(float desired, float top, float height, ref float left, float right)
    {
        float width = Math.Min(desired, right - left);
        var slot = new RectangleF(left, top, width, height);
        left = Math.Min(right, left + width + _segmentGap);
        return slot;
    }

    internal RectangleF ReadToolboxSegmentSlot(float width) =>
        ReadSegmentAppendSlot(LocalBounds.Size, width);

    internal bool HasStockAppendLayout =>
        CompositionIfAny is { Parts: [{ Part: var part, Layer: CompositionLayer.Overlay }] } && ReferenceEquals(part, _topEdge);

    internal RectangleF ReadSegmentAppendSlot(SizeF size, float width,
        Func<Control, SizeF>? desired = null, Action<Control, RectangleF>? arrange = null)
    {
        var padding = Padding;
        float left = padding.Left;
        float right = Math.Max(left, size.Width - padding.Right);
        float height = Math.Max(0, size.Height - padding.Vertical);
        foreach (var child in _controls)
        {
            if (child.Visible && (child.HorizontalAlignment is not (Alignment.Start or Alignment.End) ||
                child.IsMeasureDirty || child.IsLayoutDirty)) { return RectangleF.Empty; }
        }
        for (int i = _controls.Count - 1; i >= 0; i--)
        {
            var child = _controls[i];
            if (child.Visible && child.HorizontalAlignment == Alignment.End)
            {
                var slot = TrailingSlot((desired?.Invoke(child) ?? child.DesiredSize).Width, padding.Top, height, left, ref right);
                arrange?.Invoke(child, slot);
            }
        }
        foreach (var child in _controls)
        {
            if (child.Visible && child.HorizontalAlignment == Alignment.Start)
            {
                var slot = LeadingSlot((desired?.Invoke(child) ?? child.DesiredSize).Width, padding.Top, height, ref left, right);
                arrange?.Invoke(child, slot);
            }
        }
        return right - left >= width ? new(left, padding.Top, width, height) : RectangleF.Empty;
    }

    private LineStroke ResolveTopEdge(in RectangleF bounds, in PaintContext context)
    {
        float border = context.Theme.Metrics.BorderWidth;
        float y = bounds.Top + (border / 2);
        float right = bounds.Right;
        if (Surface?.Host?.Frame.CurrentMoveGeometry is { } projection &&
            projection.Bounds(this).Width != PhysicalBounds.Width)
        {
            right = bounds.Left + LayoutRounding.LogicalEdge(projection.Bounds(this).Width, context.Canvas.Scale);
        }
        return new(new(bounds.Left, y), new(right, y), context.Theme.Border, border);
    }
}
