using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed partial class TextRenderer
{
    private readonly TextLayoutCache _layouts;
    private readonly GlyphMaskCache _glyphs = new();
    private readonly DrawingPath _vectorPath = new();
    private readonly GlyphPathSink _vectorSink;
    private readonly PathRasterizer _vectorRasterizer = new();
    private Theme _theme;

    internal TextRenderer(TextLayoutCache layouts, float scale, Theme theme)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        ArgumentNullException.ThrowIfNull(theme);
        _layouts = layouts;
        _theme = theme;
        SetScale(scale);
        _vectorSink = new(_vectorPath);
    }

    internal float Scale { get; private set; }
    internal object RowCacheIdentity => _layouts.RowCacheIdentity;
    internal long FontGeneration => _layouts.FontGeneration;

    internal void SetScale(float scale)
    {
        if (!(scale > 0) || !float.IsFinite(scale)) { throw new ArgumentOutOfRangeException(nameof(scale)); }
        Scale = scale;
    }

    internal void SetTheme(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        _theme = theme;
    }

    internal TextLayoutOptions ShortcutOptions(Font font, float maximumWidth,
        TextWrapping wrapping = TextWrapping.NoWrap, TextTrimming trimming = TextTrimming.None,
        Alignment horizontalAlignment = Alignment.Start)
    {
        bool monospace = string.Equals(font.Family, _theme.MonospaceFont.Family, StringComparison.OrdinalIgnoreCase);
        double baseSize = monospace ? _theme.MonospaceFont.Size : _theme.Font.Size;
        double baseHeight = monospace ? _theme.Metrics.MonospaceLineHeight : _theme.Metrics.LineHeight;
        double height = baseHeight * font.Size / baseSize;
        return new()
        {
            MaximumWidth = maximumWidth,
            Wrapping = wrapping,
            Trimming = trimming,
            HorizontalAlignment = horizontalAlignment,
            LineHeight = (float)Math.Clamp(height, float.Epsilon, float.MaxValue),
        };
    }

    internal SizeF Measure(string text, Font font, TextLayoutOptions options) => _layouts.Measure(text, font, options);

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(TextSource source, int start, int length, Font font,
        TextLayoutOptions options, TextStyles? styles = null, RowTextBatch? rowBatch = null)
        => _layouts.Acquire(source, start, length, font, options, styles, rowBatch);

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(string text, Font font,
        TextLayoutOptions options, RowTextBatch? rowBatch = null) => _layouts.Acquire(text, font, options, rowBatch);

    private DisplayText? _display;

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareDisplay(
        ReadOnlySpan<char> text, Font font, TextLayoutOptions options, float height) =>
        (_display ??= new()).Prepare(this, text, font, options, height);

    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareBounded(
        string text, Font font, TextLayoutOptions options, float height)
    {
        if (text.Length > 512 && DisplayText.CanClip(options, height) &&
            (options.Wrapping == TextWrapping.Wrap || !HardLineBreak.Contains(text)))
        {
            return PrepareDisplay(text, font, options, height);
        }
        return _layouts.Acquire(text, font, options);
    }

    internal SizeF Measure(string text, Font font, SizeF available, TextWrapping wrapping)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        if (float.IsNaN(available.Width) || float.IsNaN(available.Height) || available.Width < 0 || available.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(available));
        }

        using var prepared = PrepareBounded(text, font, ShortcutOptions(font, available.Width, wrapping), available.Height);
        return new((float)prepared.Value.Width, (float)prepared.Value.Height);
    }

    internal void DrawString(Canvas canvas, string text, Font font, RectangleF bounds, Color color,
        TextLayoutOptions options, Alignment verticalAlignment = Alignment.Start)
    {
        Validate(canvas, color);
        PixelGeometry.Validate(bounds);
        ValidateAlignment(verticalAlignment);
        if (!canvas.IntersectsPaint(bounds)) { return; }
        using var layout = PrepareBounded(text, font, options with { MaximumWidth = bounds.Width }, bounds.Height);
        DrawPreparedCore(canvas, layout.Value, bounds, color, verticalAlignment);
    }

    internal void DrawPrepared(Canvas canvas, TextLayoutBuffer prepared, RectangleF bounds, Color color,
        Alignment verticalAlignment = Alignment.Start)
    {
        Validate(canvas, color);
        PixelGeometry.Validate(bounds);
        ValidateAlignment(verticalAlignment);
        DrawPreparedCore(canvas, prepared, bounds, color, verticalAlignment);
    }

    internal PrintableAsciiRaster? PreparePrintableAsciiRaster(Font font, float width)
    {
        var options = ShortcutOptions(font, width);
        var ink = new (int Top, int Bottom)['~' - ' ' + 1];
        double? baseline = null;
        for (char character = ' '; character <= '~'; character++)
        {
            using var layout = _layouts.Acquire(character.ToString(), font, options);
            var lines = layout.Value.Lines;
            if (lines.Length != 1) { return null; }
            if (lines[0].Run.Glyphs.IsEmpty) { continue; }
            if (baseline is { } expected && expected != lines[0].Baseline) { return null; }
            baseline = lines[0].Baseline;
            ink[character - ' '] = FittedVerticalInk(lines[0].Run.Glyphs);
        }
        return baseline is { } value ? new(value, ink) : null;
    }

    private (int Top, int Bottom) FittedVerticalInk(ReadOnlySpan<TextRunGlyph> glyphs)
    {
        // Fitting can only shrink toward the baseline. Include that endpoint and a pixel for raster phase rounding.
        double top = 0, bottom = 0;
        bool hasInk = false;
        foreach (ref readonly var glyph in glyphs)
        {
            var outline = glyph.Face.GetOutline(glyph.GlyphId);
            if (outline.IsEmpty) { continue; }
            var bounds = outline.ControlBox();
            double unit = (double)glyph.FontSize * Scale / glyph.Face.UnitsPerEm;
            double offset = glyph.Y * Scale;
            top = Math.Min(top, offset - bounds.MaxY * unit);
            bottom = Math.Max(bottom, offset - bounds.MinY * unit);
            hasInk = true;
        }
        return hasInk ? (LayoutRounding.RoundPhysical(Math.Floor(top) - 1), LayoutRounding.RoundPhysical(Math.Ceiling(bottom) + 1))
            : default;
    }

    internal sealed record PrintableAsciiRaster(double Baseline, (int Top, int Bottom)[] Ink);

    internal void DrawStringFitted(Canvas canvas, string text, Font font, RectangleF bounds, Color color)
    {
        Validate(canvas, color);
        PixelGeometry.Validate(bounds);
        if (text.Length == 0 || bounds.Width == 0 || bounds.Height == 0) { return; }

        using var layout = _layouts.Acquire(text, font, ShortcutOptions(font, bounds.Width));
        if (FitHorizontal(canvas, layout.Value, bounds, out double x, out double fit))
        {
            DrawPreparedCore(canvas, layout.Value, bounds, color, new DevicePoint(x, bounds.Y), fit);
        }
    }

    internal void CollectFittedBaselines(string text, Font font, float width, List<double> baselines)
    {
        using var layout = _layouts.Acquire(text, font, ShortcutOptions(font, width));
        foreach (ref readonly var line in layout.Value.Lines)
        {
            if (!line.Run.Glyphs.IsEmpty && !baselines.Contains(line.Baseline)) { baselines.Add(line.Baseline); }
        }
    }

    internal bool HasWideGlyphInk(Canvas canvas, string text, Font font, in RectangleF cell)
    {
        using var layout = _layouts.Acquire(text, font, ShortcutOptions(font, cell.Width));
        var lines = layout.Value.Lines;
        if (lines.Length != 1 || lines[0].Run.Glyphs is not [{ GlyphId: > 0 } glyph] ||
            !System.Text.Rune.TryGetRuneAt(text, 0, out var rune) || glyph.Face.GetGlyphIndex(rune.Value) == 0) { return false; }
        var (left, right) = layout.Value.HorizontalInk();
        var edges = PixelGeometry.SnapEdges(cell, canvas.PhysicalOrigin, Scale);
        double cellWidth = edges.Right - edges.Left;
        return cellWidth > 0 && (right - left) * Scale > cellWidth &&
            !TryTranslateGlyphs(canvas, layout.Value, cell.X, edges.Left, edges.Right, out _);
    }

    internal bool TryPrepareFittedStripGlyph(Canvas canvas, string text, Font font, in RectangleF bounds, out FittedStripGlyph glyph)
    {
        glyph = default;
        using var layout = _layouts.Acquire(text, font, ShortcutOptions(font, bounds.Width));
        var lines = layout.Value.Lines;
        if (lines.Length != 1 || lines[0].Run.Glyphs.Length != 1 ||
            !FitHorizontal(canvas, layout.Value, bounds, out double x, out double fit)) { return false; }

        ref readonly var line = ref lines[0];
        glyph = new(line.Run.Glyphs[0], font.Size, x + line.X * fit, line.Baseline, fit);
        return true;
    }

    internal void DrawFittedStripGlyph(Canvas canvas, in FittedStripGlyph glyph, in RectangleF bounds, Color ink)
    {
        using var clip = canvas.Clip(bounds);
        canvas.RefuseUnrecordedPdfPaint("The fitted glyph drawing does not carry its source text.");
        ReadOnlySpan<TextRunGlyph> run = [glyph.Glyph];
        DrawGlyphs(canvas, run, glyph.FontSize, glyph.X, bounds.Y + glyph.Baseline,
            PixelOperations.Premultiply(ink), TextCoverage.ForColor(ink), glyphScale: glyph.Scale);
    }

    internal readonly record struct FittedStripGlyph(TextRunGlyph Glyph, float FontSize, double X, double Baseline, double Scale);

    private bool FitHorizontal(Canvas canvas, TextLayoutBuffer layout, in RectangleF bounds, out double x, out double fit)
    {
        var (left, right) = layout.HorizontalInk();
        var edges = PixelGeometry.SnapEdges(bounds, canvas.PhysicalOrigin, Scale);
        const double halfPhase = 0.5 / GlyphMaskCache.HorizontalPhases;
        double natural = canvas.PhysicalOrigin.AddX((double)bounds.X * Scale);
        double first = natural + (left * Scale);
        double last = natural + (right * Scale);
        fit = 1;
        x = bounds.X;
        if (right <= left || (first - halfPhase >= edges.Left && last + halfPhase <= edges.Right)) { return true; }

        double cellWidth = edges.Right - edges.Left;
        double inkWidth = (right - left) * Scale;
        if (inkWidth <= cellWidth + (2 * halfPhase) &&
            TryTranslateGlyphs(canvas, layout, bounds.X, edges.Left, edges.Right, out double translation))
        {
            x += translation / Scale;
            return true;
        }

        // Fit to the whole snapped cell before applying damage or ancestor clips. Reserve half a glyph phase at each edge.
        double width = cellWidth - (2 * halfPhase);
        if (width <= 0) { return false; }
        fit = Math.Min(1, width / inkWidth);
        double minimum = edges.Left + halfPhase - (left * Scale * fit);
        double maximum = edges.Right - halfPhase - (right * Scale * fit);
        x += (Math.Clamp(natural, minimum, Math.Max(minimum, maximum)) - natural) / Scale;
        return true;
    }

    private bool TryTranslateGlyphs(Canvas canvas, TextLayoutBuffer layout, float x, double left, double right,
        out double translation)
    {
        const int phases = GlyphMaskCache.HorizontalPhases;
        const double halfPhase = 0.5 / phases;
        double minimum = double.NegativeInfinity;
        double maximum = double.PositiveInfinity;
        translation = 0;

        // Intersect the translations that round each glyph to an allowed phase at its original size.
        foreach (var line in layout.Lines)
        {
            foreach (var glyph in line.Run.Glyphs)
            {
                var outline = glyph.Face.GetOutline(glyph.GlyphId);
                if (outline.IsEmpty) { continue; }
                var box = outline.ControlBox();
                double unit = ((double)glyph.FontSize * Scale) / glyph.Face.UnitsPerEm;
                double origin = canvas.PhysicalOrigin.AddX(((double)x + line.X + glyph.X) * Scale);
                double first = Math.Ceiling((left - (box.MinX * unit)) * phases) / phases;
                double last = Math.Floor((right - (box.MaxX * unit)) * phases) / phases;
                minimum = Math.Max(minimum, first - halfPhase - origin);
                maximum = Math.Min(maximum, last + halfPhase - origin);
                if (minimum >= maximum) { return false; }
            }
        }

        if (minimum <= 0 && maximum > 0) { return true; }
        // Land inside the nearest allowed phase instead of on its rounding boundary.
        double inset = Math.Min(halfPhase, (maximum - minimum) / 2);
        translation = minimum > 0 ? minimum + inset : maximum - inset;
        return true;
    }

    internal void DrawTransient(Canvas canvas, ReadOnlySpan<char> text, Font font, RectangleF bounds, Color color,
        TextLayoutBuffer workspace)
    {
        var options = ShortcutOptions(font, bounds.Width, trimming: TextTrimming.CharacterEllipsis) with { MaximumLineCount = 1 };
        _layouts.BuildTransient(text, font, options, workspace);
        DrawPrepared(canvas, workspace, bounds, color, Alignment.Center);
    }

    internal void DrawPreparedAt(Canvas canvas, TextLayoutBuffer prepared, RectangleF bounds, Color color, DevicePoint origin)
    {
        Validate(canvas, color);
        PixelGeometry.Validate(bounds);
        DrawPreparedCore(canvas, prepared, bounds, color, origin);
    }

    internal void DrawSelectedLine(Canvas canvas, in BufferLine line, float fontSize, DevicePoint origin, Color ink)
    {
        if (canvas.RasterBounds.IsEmpty) { return; }
        canvas.RefuseUnrecordedPdfPaint("The PDF target does not support this selected text foreground.");
        DrawGlyphs(canvas, line.Run.Glyphs, fontSize, origin.X + line.X, origin.Y + line.Baseline,
            PixelOperations.Premultiply(ink), TextCoverage.ForColor(ink), useGlyphColors: false);
    }

    internal void DrawPreparedSelection(Canvas canvas, TextLayoutBuffer prepared, RectangleF bounds, Color color,
        DevicePoint origin, ReadOnlyMemory<Rectangle> selectedClips, Color selectedInk)
    {
        canvas.RefuseUnrecordedPdfPaint("The PDF target does not support this selected text foreground.");
        canvas.SetSelectedTextInk(selectedClips, PixelOperations.Premultiply(selectedInk), TextCoverage.ForColor(selectedInk));
        try { DrawPreparedAt(canvas, prepared, bounds, color, origin); }
        finally { canvas.SetSelectedTextInk(default, 0, default); }
    }

    private void DrawPreparedCore(Canvas canvas, TextLayoutBuffer prepared, RectangleF bounds, Color color,
        Alignment verticalAlignment)
    {
        DevicePoint origin = Placement(bounds, prepared.Width, prepared.Height, prepared.Options.HorizontalAlignment, verticalAlignment);
        DrawPreparedCore(canvas, prepared, bounds, color, origin);
    }

    private void DrawPreparedCore(Canvas canvas, TextLayoutBuffer prepared, RectangleF bounds, Color color, DevicePoint origin,
        double glyphScale = 1)
    {
        using var clip = canvas.Clip(bounds);
        uint pixel = PixelOperations.Premultiply(color);
        if (canvas.ExportTarget is { } capture)
        {
            try
            {
                foreach (BufferLine line in prepared.Lines)
                {
                    capture.DrawLine(canvas, prepared.Characters.Slice(line.Start - prepared.CharacterOffset, line.VisibleLength),
                        line.Run.Glyphs, line.Run.Clusters,
                        origin.X + (line.X * glyphScale), origin.Y + line.Y, origin.Y + line.Baseline,
                        line.Width * glyphScale, line.Height, pixel, line.IsTrimmed, glyphScale, prepared.ImmutableText);
                }
            }
            catch (Export.PdfExportException error) when (canvas.PdfObservation is { } observer) { observer.CannotRecord(error); }
            if (canvas.ExportCapture is not null) { return; }
        }
        var transfer = TextCoverage.ForColor(color);
        foreach (BufferLine line in prepared.Lines)
        {
            DrawGlyphs(canvas, line.Run.Glyphs, prepared.Font.Size, origin.X + (line.X * glyphScale), origin.Y + line.Baseline,
                pixel, transfer, glyphScale: glyphScale);
        }
    }

    internal void DrawLayout(Canvas canvas, TextLayout layout, PointF origin, Color color)
    {
        Validate(canvas, color);
        ArgumentNullException.ThrowIfNull(layout);
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y)) { throw new ArgumentOutOfRangeException(nameof(origin)); }
        uint pixel = PixelOperations.Premultiply(color);
        if (canvas.ExportTarget is { } capture)
        {
            try
            {
                foreach (LayoutLine line in layout.PreparedLines)
                {
                    capture.DrawLine(canvas, layout.Text.AsSpan(line.Start, line.VisibleLength),
                        line.Run.Glyphs, line.Run.Clusters,
                        origin.X + line.X, origin.Y + line.Y, origin.Y + line.Baseline,
                        line.Width, line.Height, pixel, line.IsTrimmed, originalText: layout.Text);
                }
            }
            catch (Export.PdfExportException error) when (canvas.PdfObservation is { } observer) { observer.CannotRecord(error); }
            if (canvas.ExportCapture is not null) { return; }
        }
        var transfer = TextCoverage.ForColor(color);
        foreach (LayoutLine line in layout.PreparedLines)
        {
            DrawGlyphs(canvas, line.Run.Glyphs, layout.Font.Size, origin.X + line.X, origin.Y + line.Baseline, pixel, transfer);
        }
    }

    private void Validate(Canvas canvas, Color color)
    {
        canvas.EnsurePainting();
        _ = PixelOperations.Premultiply(color);
        if (canvas.Scale != Scale) { throw new InvalidOperationException("The text renderer scale must match its surface."); }
    }

    private static void ValidateAlignment(Alignment value)
    {
        if (value is not (Alignment.Start or Alignment.Center or Alignment.End))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    internal static DevicePoint Placement(RectangleF bounds, double width, double height, Alignment horizontal, Alignment vertical)
        => new(bounds.X + Offset(horizontal, bounds.Width, width), bounds.Y + Offset(vertical, bounds.Height, height));

    private static double Offset(Alignment value, double available, double extent) => value switch
    {
        Alignment.Center => (available - extent) / 2,
        Alignment.End => available - extent,
        _ => 0,
    };
}
