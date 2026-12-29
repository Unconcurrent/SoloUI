using System.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

public abstract partial class TextField
{
    private bool _scrollToEnd;

    /// <summary>Shows the last line after layout without moving keyboard focus or changing selection.</summary>
    public void ScrollToEnd()
    {
        _keepCaretInView = false;
        _scrollToEnd = true;
        Invalidate(Affects.Measure);
    }

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        _arranging = true;
        try
        {
            var layout = ReadFieldLayout(size);
            _fieldBounds = layout.Field;
            _errorBounds = layout.Error;
            _textBounds = layout.Entry;
            ArrangeFieldBar(_verticalBar, layout.Vertical);
            ArrangeFieldBar(_horizontalBar, layout.Horizontal);
            _entry.Arrange(_textBounds);
            _scroll.SetGeometry(layout.Extent, _textBounds.Size, Surface?.Scale ?? 1);
            if (_scrollToEnd && _textBounds.Height > 0)
            {
                _scrollToEnd = false;
                _scroll.SetOffset(new(0, _scroll.Travel.Height));
            }
            else if (_keepCaretInView) { RevealCaret(); }
            _edit.RelocateNativeCaret();
        }
        finally { _arranging = false; }
    }

    private static void ArrangeFieldBar(ScrollBar? bar, FieldBarLayout layout)
    {
        if (bar is null) { return; }
        bar.Visible = layout.Shown;
        bar.ArrangeExact(layout.Slot);
    }

    private FieldLayout ReadFieldLayout(SizeF size)
    {
        ThemeMetrics metrics = EffectiveTheme.Metrics;
        float gap = _error.Length == 0 ? 0 : metrics.SpacingUnit;
        float message = _error.Length == 0 ? 0 : _errorMessage.MeasureDisplayed(size.Width).Height;
        float height = Math.Max(0, size.Height - gap - message);
        var field = new RectangleF(0, 0, size.Width, height);
        var error = new RectangleF(0, height + gap, size.Width, Math.Min(message, size.Height));
        var entry = ReadEntryBounds(field.Size);
        // When hard breaks alone force the vertical bar, skip layout at a width
        // that will never be painted. Keep the wrap index for the displayed width.
        bool needsBar = _verticalBar is not null && Document.HasHardBreaks && Surface?.TextRenderer is { } renderer
            && Document.Lines.Count * renderer.ShortcutOptions(Font, entry.Width).LineHeight > entry.Height;
        var content = needsBar ? SizeF.Empty : _entry.MeasureDisplayed(entry.Width);
        FieldBarLayout vertical = default;
        FieldBarLayout horizontal = default;
        if (_verticalBar is not null && _horizontalBar is not null)
        {
            float thickness = metrics.ScrollBarSize;
            bool showHorizontal = _entry.Wrapping == TextWrapping.NoWrap && content.Width > entry.Width;
            bool showVertical = needsBar || content.Height > entry.Height - (showHorizontal ? thickness : 0);
            if (showVertical)
            {
                entry.Width = Math.Max(0, entry.Width - thickness);
                content = _entry.MeasureDisplayed(entry.Width);
                showHorizontal |= _entry.Wrapping == TextWrapping.NoWrap && content.Width > entry.Width;
            }
            float barWidth = showVertical ? Math.Min(size.Width, thickness) : 0;
            float barHeight = showHorizontal ? Math.Min(height, thickness) : 0;
            entry.Height = Math.Max(0, entry.Height - barHeight);
            vertical = new(new(size.Width - barWidth, 0, barWidth, height - barHeight), showVertical);
            horizontal = new(new(0, height - barHeight, size.Width - barWidth, barHeight), showHorizontal);
        }
        return new(field, error, entry, new(content.Width + metrics.BorderWidth, content.Height), vertical, horizontal);
    }

    internal readonly record struct FieldBarLayout(RectangleF Slot, bool Shown);

    internal readonly record struct FieldLayout(RectangleF Field, RectangleF Error, RectangleF Entry, SizeF Extent,
        FieldBarLayout Vertical, FieldBarLayout Horizontal);

    private RectangleF ReadEntryBounds(SizeF field)
    {
        var padding = Padding;
        float insetY = _edit.Multiline && padding.Top <= 0 ? EffectiveTheme.Metrics.SpacingUnit : padding.Top;
        float top = Math.Min(field.Height, insetY);
        float left = padding.Left + LeadingInset;
        return new(left, top, Math.Max(0, field.Width - left - padding.Right - TrailingInset),
            Math.Max(0, field.Height - top - (_edit.Multiline ? insetY : padding.Bottom)));
    }
}
