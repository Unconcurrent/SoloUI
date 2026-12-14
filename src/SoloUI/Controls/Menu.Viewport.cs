using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class Menu
{
    internal Action<MenuItem?>? HighlightChanged { get; set; }

    private void Highlight(MenuItem? item, bool reveal = false)
    {
        _keepHighlightVisible = reveal && item is not null;
        if (_keepHighlightVisible && item is not null && NeedsRowReveal(item)) { Invalidate(Affects.Measure); }
        if (_highlighted == item) return;

        _highlighted?.Invalidate(Affects.Paint);
        _highlighted = item;
        item?.Invalidate(Affects.Paint);
        HighlightChanged?.Invoke(item);
    }

    private readonly ScrollBar _verticalBar = new MenuScrollBar { Orientation = Orientation.Vertical };
    private readonly Scroll _scroll;
    private float _contentHeight;
    private bool _keepHighlightVisible;
    private bool _resumeFromViewport;
    internal bool WrapItemCaptions { get; init; }

    /// <summary>Measures the items stacked: at least 160 wide and as wide as the widest.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The desired size.</returns>
    protected override SizeF MeasureCore(SizeF available)
    {
        var padding = Padding;
        float barReserve = WrapItemCaptions ? EffectiveTheme.Metrics.ScrollBarSize : 0;
        float rowOffer = WrapItemCaptions ? MathF.Max(0, RowWidth(available.Width) - barReserve) : float.PositiveInfinity;
        var room = new SizeF(rowOffer, float.PositiveInfinity);
        float width = _minimumWidth, bottom = padding.Top;
        foreach (var child in PublicChildren)
        {
            if (!child.Visible)
            {
                child.Measure(SizeF.Empty);
                continue;
            }

            var desired = child.Measure(room);
            width = MathF.Max(width, desired.Width);
            bottom += desired.Height;
        }

        _contentHeight = bottom + padding.Bottom;
        return new SizeF(width + padding.Horizontal + barReserve, _contentHeight);
    }

    /// <summary>Places the items one below another across the full width, separators included.</summary>
    /// <param name="size">The menu's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var padding = Padding;
        var scale = Surface?.Scale ?? 1f;
        _scroll.SetGeometry(size.Width, _contentHeight, size, scale);
        bool overflow = _scroll.Travel.Height > 0;
        if (overflow && _keepHighlightVisible && _highlighted is { Visible: true } item) { RevealRow(item, scale); }

        float barWidth = overflow ? MathF.Min(EffectiveTheme.Metrics.ScrollBarSize, size.Width / 2) : 0;
        var barSlot = barWidth > 0 ? new RectangleF(size.Width - barWidth, 0, barWidth, size.Height) : RectangleF.Empty;
        _verticalBar.ArrangeExact(barSlot);

        var top = padding.Top;
        var width = RowWidth(size.Width);
        foreach (var child in PublicChildren)
        {
            if (!child.Visible)
            {
                child.ArrangeExact(new RectangleF(padding.Left, top, 0, 0));
                continue;
            }

            var height = child.DesiredSize.Height;
            child.ArrangeAligned(new RectangleF(padding.Left, top, width, height), Alignment.Stretch, Alignment.Stretch,
                overflow ? (0, _scroll.PixelY) : null);
            top += height;
        }

        if (_resumeFromViewport && _highlighted is { } highlighted &&
            WindowFrame.ClipOf(highlighted) is not { Width: > 0, Height: > 0 })
        {
            Highlight(null);
        }
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        _scroll.ConsumeWheel(e, EffectiveTheme.Metrics.MenuItemHeight, scrollsHorizontally: false, scrollsVertically: true);
        return default;
    }

    internal override TouchGestures DirectTouchGestures => TouchGestures.Pan;

    internal override bool SupportsTouchPanMomentum => true;

    internal override PointF ConsumeTouchPan(PointF amount) => _scroll.ConsumeTouchPan(amount, horizontal: false);

    private float RowWidth(float width) => MathF.Max(0, width - Padding.Horizontal);

    // The overlay changes what the row paints, while its bounds stay stable through a height change.
    internal float RowPaintWidth(MenuItem row) => _verticalBar.Bounds.Width > 0
        ? Math.Clamp(_verticalBar.Bounds.Left - row.Bounds.Left, 0, row.LocalBounds.Width)
        : row.LocalBounds.Width;

    private bool NeedsRowReveal(MenuItem item) => _scroll.Travel.Height > 0 &&
        (item.PhysicalBounds.Top < PhysicalBounds.Top || item.PhysicalBounds.Bottom > PhysicalBounds.Bottom);

    private void RevealRow(MenuItem item, float scale)
    {
        float top = Padding.Top;
        foreach (var child in PublicChildren)
        {
            if (!child.Visible) { continue; }
            float bottom = top + child.DesiredSize.Height;
            if (child == item)
            {
                var begin = LayoutRounding.NearestPhysical((double)top * scale) / scale;
                var end = LayoutRounding.NearestPhysical((double)bottom * scale) / scale;
                var offset = _scroll.RenderedY;
                var height = _scroll.Viewport.Height;
                if (begin < offset || end - begin > height) { _scroll.SetDuringLayout(0, begin); }
                else if (end > offset + height) { _scroll.SetDuringLayout(0, end - height); }
                return;
            }
            top = bottom;
        }
    }

    private void ViewportMoved(Point? _, bool fromLayout)
    {
        if (fromLayout) { return; }
        _keepHighlightVisible = false;
        _resumeFromViewport = true;
        _pointerPress = null;
        StopResting();
        _openSubmenu?.Close();
        Invalidate(Affects.Measure | Affects.Paint);
    }

    private void ResetViewport()
    {
        _resumeFromViewport = false;
        if (_scroll.RenderedY != 0) { Invalidate(Affects.Measure); }
        _scroll.SetDuringLayout(0, 0);
    }

    private bool SettleViewportInput()
    {
        if (!_resumeFromViewport || !IsLayoutDirty || Surface is not { Host: { } host } surface) { return true; }
        host.Frame.SettleCurrentLayout(surface);
        return Surface == surface && surface.Host == host && !host.IsRetiring;
    }

    // With the old highlight clipped, arrows start at the leading or trailing edge of the scrolled rows.
    private int ArrowStart(int step, int current)
    {
        if (current >= 0) { return current; }
        var rows = PublicChildren;
        int start = step > 0 ? -1 : rows.Length;
        if (!_resumeFromViewport) { return start; }

        var viewport = WindowFrame.ClipOf(this);
        for (int index = start + step; index >= 0 && index < rows.Length; index += step)
        {
            var row = rows[index];
            var bounds = row.PhysicalBounds;
            if (!row.Visible || bounds.Width == 0 || bounds.Height == 0) { continue; }
            if (step > 0 ? bounds.Bottom > viewport.Top : bounds.Top < viewport.Bottom)
            {
                return index - step;
            }
        }
        return start;
    }

    private sealed class MenuScrollBar : ScrollBar
    {
        protected override Color DefaultBackColor(Theme theme) => theme.Popover;
    }
}
