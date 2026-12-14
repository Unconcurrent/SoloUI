using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

internal sealed partial class TabStrip
{
    private HeaderWidths[] _naturalWidths = new HeaderWidths[8];
    private float[] _ends = new float[8];
    private float[] _projectedEnds = [];
    private float _naturalWidth;
    private float _headerLaneWidth;
    private int _count;
    private float _chooserTitleWidth;

    private HeaderLayout LiveHeaders => new(_ends.AsSpan(0, _count), _headerLaneWidth);

    protected override SizeF MeasureCore(SizeF available)
    {
        var pages = _view.Pages;
        _count = pages.Count;
        if (_ends.Length < _count)
        {
            int capacity = Math.Max(_count, _ends.Length * 2);
            Array.Resize(ref _naturalWidths, capacity);
            Array.Resize(ref _ends, capacity);
        }

        if (_view.AdaptiveCaptionHeaders)
        {
            var unbounded = new SizeF(float.PositiveInfinity, float.PositiveInfinity);
            _chooserTitleWidth = MeasureText("Tabs", unbounded).Width;
        }
        _naturalWidth = 0;
        for (int index = 0; index < _count; index++)
        {
            var page = pages[index];
            var width = MeasureHeader(page.HeaderText, page.CanClose, page.Icon);
            _naturalWidths[index] = width;
            _naturalWidth += width.Compact;
        }

        return new SizeF(MathF.Min(_naturalWidth, available.Width), Metrics.TabHeight);
    }

    protected override void ArrangeCore(SizeF size)
    {
        var scale = Surface?.Scale ?? 1f;
        var headers = LayoutHeaders(size, scale, _ends);
        _revealSelected |= headers.Lane != _headerLaneWidth;
        _headerLaneWidth = headers.Lane;
        var viewport = new SizeF(headers.Lane, size.Height);
        _scroll.SetGeometry(headers.Width, size.Height, viewport, scale);
        int selected = _view.SelectedIndex;
        if (_drag is null && _revealSelected && (uint)selected < (uint)_count)
        {
            _scroll.SetDuringLayout(RevealOffset(headers.Start(selected), headers.End(selected), headers.Lane, Offset), 0);
        }

        _revealSelected = false;
        if (!HasHeaderOverflow && _menuAnchoredToOverflow && _overflowMenu?.IsOpen == true) { _overflowMenu.Close(); }
    }

    internal float ResizeHeaderWidth => _naturalWidth;

    internal float ProjectResizeOffset(SizeF size, float scale)
    {
        var headers = ProjectHeaders(size, scale);
        var viewport = new SizeF(headers.Lane, size.Height);
        var (pixels, limit) = _scroll.ProjectGeometry(new SizeF(headers.Width, size.Height), viewport, scale);
        float offset = (float)(pixels.X / (double)scale);
        int selected = _view.SelectedIndex;
        if ((!_revealSelected && headers.Lane == _headerLaneWidth) || (uint)selected >= (uint)_count) { return offset; }
        var requested = RevealOffset(headers.Start(selected), headers.End(selected), headers.Lane, offset);
        return Scroll.ProjectRequestedOffset(requested, limit.X, scale);
    }

    private HeaderLayout ProjectHeaders(SizeF size, float scale, float? appendedWidth = null)
    {
        int count = _count + (appendedWidth.HasValue ? 1 : 0);
        if (_projectedEnds.Length < count)
        {
            Array.Resize(ref _projectedEnds, Math.Max(count, _ends.Length));
        }

        return LayoutHeaders(size, scale, _projectedEnds, appendedWidth);
    }

    private HeaderLayout LayoutHeaders(SizeF size, float scale, float[] ends, float? appendedWidth = null)
    {
        float extra = appendedWidth.GetValueOrDefault();
        var widths = _naturalWidths.AsSpan(0, _count);
        var offer = _view.AdaptiveCaptionHeaders
            ? FitCaptionHeaders(size, scale, widths, extra, Metrics.SmallIconSize + Inset)
            : new HeaderOffer(HeaderWidth(size, _naturalWidth + extra, scale), float.PositiveInfinity, false);
        float end = 0;
        for (int index = 0; index < _count; index++)
        {
            end += Math.Min(offer.Lane, offer.WidthOf(widths[index]));
            ends[index] = end;
        }

        int count = _count;
        if (appendedWidth is { } width)
        {
            ends[count++] = end + Math.Min(offer.Lane, offer.WidthOf(ExtraHeader(width)));
        }
        return new(ends.AsSpan(0, count), offer.Lane);
    }

    internal static void PaintStripFace(Canvas canvas, RectangleF bounds, Theme theme)
    {
        canvas.FillRectangle(bounds, theme.Card);
        PaintStripRule(canvas, bounds, theme);
    }

    internal static void PaintStripRule(Canvas canvas, RectangleF bounds, Theme theme)
    {
        var line = Math.Min(bounds.Height, theme.Metrics.BorderWidth);
        canvas.FillRectangle(new RectangleF(bounds.X, bounds.Bottom - line, bounds.Width, line), theme.Border);
    }

    private static void PaintHeaderBorder(Canvas canvas, HeaderFace face)
    {
        if (face.Border.IsEmpty) { return; }
        var bounds = face.Fill.Bounds;
        if (canvas.ExportTarget is not null || face.Gradient is not null)
        {
            canvas.DrawRoundedRectangle(bounds, face.Radius, face.Border, face.BorderWidth);
            return;
        }

        float middle = bounds.Top + bounds.Height / 2;
        var softer = Color.FromArgb(face.Border.A / 2, face.Border);
        using (canvas.Clip(RectangleF.FromLTRB(bounds.Left, bounds.Top, bounds.Right, middle)))
        {
            var gradient = new LinearGradient(new(0, bounds.Top), new(0, middle), face.Border, softer);
            canvas.DrawRoundedRectangle(bounds, face.Radius, gradient, face.BorderWidth);
        }
        using (canvas.Clip(RectangleF.FromLTRB(bounds.Left, middle, bounds.Right, bounds.Bottom)))
        {
            var gradient = new LinearGradient(new(0, middle), new(0, bounds.Bottom), softer, face.Border);
            canvas.DrawRoundedRectangle(bounds, face.Radius, gradient, face.BorderWidth);
        }
    }

    private (Visuals.RectangleFill Face, Visuals.ArtworkMark Artwork, bool Glow) PrepareClose(
        Theme theme, TabPage? page, RectangleF bounds, Color ink, bool selected, bool hovered)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || !selected && !hovered) { return default; }
        var state = _pressedPage == page && _pressedClose && _press.IsPressed ? VisualState.Pressed
            : hovered && _hoverClose ? VisualState.Hovered : VisualState.Default;
        bool glow = _view.UseMacCaptionTabs && state == VisualState.Hovered;
        var face = state != VisualState.Default && !glow
            ? new Visuals.RectangleFill(bounds, selected ? theme.StateColor(theme.Card, state) : CaptionHover(theme, state)) : default;
        float glyphSize = _view.UseMacCaptionTabs ? 11 : theme.Metrics.SmallIconSize;
        float size = Math.Min(glyphSize, Math.Min(bounds.Width, bounds.Height));
        var glyph = new RectangleF(bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2, size, size);
        return (face, new Visuals.ArtworkMark(_close, glyph, glow && !selected ? theme.Foreground : ink), glow);
    }

    private readonly ref struct HeaderLayout
    {
        private readonly ReadOnlySpan<float> _ends;

        internal HeaderLayout(ReadOnlySpan<float> ends, float lane)
        {
            _ends = ends;
            Lane = lane;
        }

        internal float Lane { get; }
        internal float Width => _ends.IsEmpty ? 0 : _ends[^1];
        internal int Count => _ends.Length;
        internal float Start(int index) => index == 0 ? 0 : _ends[index - 1];
        internal float End(int index) => _ends[index];

        internal RectangleF Bounds(int index, float height, float offset) =>
            new(Start(index) - offset, 0, End(index) - Start(index), height);

        // The first tab whose end lies past the position.
        internal int FirstVisible(float offset)
        {
            int low = 0, high = _ends.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (_ends[middle] > offset) { high = middle; }
                else { low = middle + 1; }
            }
            return low < _ends.Length ? low : -1;
        }
    }
}
