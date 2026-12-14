using SoloUI.Text;

namespace SoloUI.Visuals;

public partial class Text
{
    /// <inheritdoc/>
    public override void Prepare(PreparationContext context)
    {
        ReleasePreparation();
        var renderer = context.TextRenderer
            ?? throw new InvalidOperationException("Preparing text requires a live surface.");
        float width = context.IsPainting ? _bounds.Width : context.Available.Width;
        TextTrimming trimming = context.IsPainting ? Trimming : TextTrimming.None;
        Font font = FontFor(context.Owner, context.Theme, context.Font);
        PrepareTrailingIcon(context.Theme.Metrics, font.Size, width);
        TextLayoutOptions options = LayoutOptions(renderer, font, width - _trailingWidth, trimming);
        if (!context.IsPainting && !Scrollable &&
            (float.IsPositiveInfinity(width) || (options.Wrapping == TextWrapping.NoWrap && width > 4096)) &&
            LayoutSource is TextDocument { HasHardBreaks: false, Length: > 512 } document &&
            LayoutStyles is null && options.LineHeight.HasValue)
        {
            _intrinsicSize = (_intrinsic ??= new()).Measure(renderer, document, font,
                options with { MaximumWidth = float.PositiveInfinity });
            return;
        }
        // Auto-sized parents may arrange children far beyond the viewport.
        // Keep the natural bounds for placement and locate the painted strip by advance.
        var damage = context.PaintDamage;
        if (context.IsPainting && !Scrollable && options.HorizontalAlignment == Alignment.Start &&
            options.Wrapping == TextWrapping.NoWrap && damage.Width > 0 && LayoutStyles is null &&
            options.MaximumWidth > damage.Width + (4 * font.Size) &&
            (trimming == TextTrimming.None || damage.Right - _bounds.Left + (2 * font.Size) < options.MaximumWidth) &&
            LayoutSource is TextDocument { HasHardBreaks: false, Length: > 512 } line)
        {
            using var strip = (_horizontal ??= new()).Prepare(renderer, line, font,
                options with { MaximumWidth = float.PositiveInfinity, Trimming = TextTrimming.None },
                Math.Max(0, damage.Left - _bounds.Left), damage.Width, -1, _intrinsic ??= new());
            _prepared = strip.Retain();
            _renderer = renderer;
            return;
        }
        RowTextBatch? rowBatch = BeginRowPreparation(context.Owner, renderer);
        try
        {
            using var layout = PrepareLayout(renderer, font, options, rowBatch,
                height: context.IsPainting ? _bounds.Height : context.Available.Height);
            _prepared = layout.Retain();
            _renderer = renderer;
        }
        catch
        {
            rowBatch?.Abort();
            throw;
        }
    }

    private ParagraphViewport? _wrapped;
    private ParagraphViewport? _alternateWidth;

    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareLayout(TextRenderer renderer, Font font,
        TextLayoutOptions options, RowTextBatch? rowBatch = null, int focus = -1, float? height = null)
    {
        TextSource source = LayoutSource;
        if (!Scrollable && source.Length > 512 && LayoutStyles is null &&
            DisplayText.CanClip(options, height ?? _bounds.Height))
        {
            using var read = source.Read();
            if (options.Wrapping == TextWrapping.Wrap ||
                !(source is TextDocument content ? content.HasHardBreaks : HardLineBreak.Contains(read.Span)))
            {
                return renderer.PrepareDisplay(read.Span, font, options, height ?? _bounds.Height);
            }
        }
        if (Scrollable && LayoutStyles is null && source is TextDocument { HasHardBreaks: false, Length: > 512 } single &&
            (options.Wrapping == TextWrapping.NoWrap || (options.LineHeight > 0 && single.Length > 4096)))
        {
            return PrepareParagraph(renderer, single, font, options, focus);
        }
        if (Scrollable && source is TextDocument { HasHardBreaks: true } document && options.LineHeight.HasValue
            && LayoutStyles is null && document.Lines.Count > 1)
        {
            return (_viewport ??= new()).Prepare(renderer, document, font, options, ScrollOffset.Y, _bounds.Height, focus);
        }
        return renderer.Prepare(source, 0, source.Length, font, options, LayoutStyles, rowBatch);
    }

    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareParagraph(TextRenderer renderer,
        TextDocument paragraph, Font font, TextLayoutOptions options, int focus)
    {
        var clip = Owner?.VisibleLocalBounds ?? _bounds;
        if (options.Wrapping == TextWrapping.NoWrap)
        {
            var visible = System.Drawing.RectangleF.Intersect(_bounds, clip);
            float offset = focus < 0 ? Math.Max(0, visible.Left - _bounds.Left) : 0;
            return (_horizontal ??= new()).Prepare(renderer, paragraph, font, options, ScrollOffset.X + offset, visible.Width, focus);
        }
        var natural = options with { MaximumWidth = float.PositiveInfinity, Wrapping = TextWrapping.NoWrap };
        if (options.MaximumWidth > clip.Width && options.MaximumWidth > 4096 &&
            (_intrinsic ??= new()).Measure(renderer, paragraph, font, natural).Width <= options.MaximumWidth)
        {
            return (_horizontal ??= new()).Prepare(renderer, paragraph, font, natural,
                Math.Max(0, clip.Left - _bounds.Left), clip.Width, focus);
        }
        if (_wrapped?.Matches(options) != true) { (_wrapped, _alternateWidth) = (_alternateWidth, _wrapped); }
        return (_wrapped ??= new()).Prepare(renderer, paragraph, font, options, ScrollOffset.Y +
            Math.Max(0, clip.Top - _bounds.Top), clip.Height, focus);
    }
}
