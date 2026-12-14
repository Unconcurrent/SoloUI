using System.Drawing;
using OneFont;

namespace SoloUI.Text;

internal sealed class TextRunBuilder(FontRegistry registry)
{
    private static readonly ShapingOptions _tabular = new() { Features = { new FontFeature("tnum", 1) } };
    private readonly ShapedRun _shaped = new();
    private readonly List<TextRunGlyph> _glyphs = [];
    private readonly List<TextRunCluster> _clusters = [];

    internal TextRun Build(ReadOnlySpan<char> text, Font font)
    {
        TextRunBuffer result = new();
        BuildInto(text, font, result);
        return result.Snapshot();
    }

    internal void BuildInto(ReadOnlySpan<char> text, Font font, TextRunBuffer destination, int sourceOffset = 0, TextStyles? styles = null,
        bool tabularDigits = false)
    {
        TextShaping.ThrowIfTooLong(text);
        long generation;
        do
        {
            generation = registry.Generation;
            BuildAttempt(text, font, destination, sourceOffset, styles, tabularDigits);
        }
        while (generation != registry.Generation);
    }

    private void BuildAttempt(ReadOnlySpan<char> text, Font font, TextRunBuffer destination, int sourceOffset, TextStyles? styles,
        bool tabularDigits)
    {
        double pen = 0;
        double ascent = 0;
        double descent = 0;
        double lineGap = 0;
        try
        {
            if (text.IsEmpty)
            {
                while (true)
                {
                    FontFace emptyFace = registry.Resolve(font) ?? throw registry.EssentialUnavailable();
                    if (AddMetrics(emptyFace, font, ref ascent, ref descent, ref lineGap)) { break; }
                    registry.Reject(emptyFace);
                }
            }

            int start = 0;
            while (start < text.Length)
            {
                int firstLength = TextSegmentation.GetGraphemeLength(text[start..]);
                TextStyleRange style = styles?.At(sourceOffset + start) ?? default;
                Font request = style.Font ?? font;
                FontFace face = registry.ResolveCluster(request, text.Slice(start, firstLength)) ?? throw registry.EssentialUnavailable();

                int end = start + firstLength;
                while (end < text.Length)
                {
                    int length = TextSegmentation.GetGraphemeLength(text[end..]);
                    if (styles is not null)
                    {
                        TextStyleRange nextStyle = styles.At(sourceOffset + end);
                        if (request != (nextStyle.Font ?? font) || style.Color != nextStyle.Color) { break; }
                    }
                    if (!ReferenceEquals(face, registry.ResolveCluster(request, text.Slice(end, length)))) { break; }
                    end += length;
                }

                double tabWidth = 0;
                try
                {
                    TextShaping.ShapeRun(text[start..end], face, _shaped, options: tabularDigits ? _tabular : null);
                    for (int index = 0; index < _shaped.GlyphCount; index++)
                    {
                        if (!TextShaping.IsInvisible(_shaped.Origins[index].CodePoint))
                        {
                            LoadOutlines(face, _shaped.Glyphs[index].GlyphId);
                        }
                    }

                    if (text[start..end].IndexOf('\t') >= 0)
                    {
                        FontFace space = registry.ResolveCluster(request, " ") ?? face;
                        tabWidth = space.GetAdvance(space.GetGlyphIndex(' ')) * (double)request.Size / space.UnitsPerEm * 4;
                        if (tabWidth <= 0) { tabWidth = (double)request.Size * 2; }
                    }
                }
                catch (FontFormatException error)
                {
                    registry.Reject(face, error);
                    continue;
                }

                if (!AddMetrics(face, request, ref ascent, ref descent, ref lineGap))
                {
                    registry.Reject(face);
                    continue;
                }

                Append(face, request, start, tabWidth, style.Color, ref pen);
                start = end;
            }

            if (ascent + descent + lineGap <= 0) { ascent = font.Size; }
            destination.Set(text.Length, _glyphs, _clusters, pen, ascent, descent, lineGap);
        }
        finally
        {
            _glyphs.Clear();
            _clusters.Clear();
            _shaped.Clear();
        }
    }

    private static void LoadOutlines(FontFace face, int glyph)
    {
        var layers = face.GetColorLayers(glyph);
        if (layers.Count == 0) { _ = face.GetOutline(glyph); }
        for (int layer = 0; layer < layers.Count; layer++) { _ = face.GetOutline(layers[layer].GlyphId); }
    }

    private void Append(FontFace face, Font font, int sourceStart, double tabWidth, Color color, ref double pen)
    {
        double unit = (double)font.Size / face.UnitsPerEm;
        foreach (ShapedClusterRange cluster in _shaped.Clusters)
        {
            double start = pen;
            int first = _glyphs.Count;
            ReadOnlySpan<ShapedGlyph> glyphs = _shaped.GlyphsOf(cluster);
            for (int index = 0; index < glyphs.Length; index++)
            {
                int codePoint = _shaped.Origins[cluster.GlyphStart + index].CodePoint;
                if (codePoint == '\t')
                {
                    pen = (Math.Floor(pen / tabWidth) + 1) * tabWidth;
                    continue;
                }

                if (TextShaping.IsInvisible(codePoint)) { continue; }
                ShapedGlyph glyph = glyphs[index];
                double advance = glyph.XAdvance * unit;
                var mark = new TextRunGlyph(face, glyph.GlyphId, sourceStart + cluster.Start,
                    pen + (glyph.XOffset * unit), -glyph.YOffset * unit, advance, font.Size, color);
                var layers = face.GetColorLayers(glyph.GlyphId);
                if (layers.Count == 0) { _glyphs.Add(mark); }
                for (int layer = 0; layer < layers.Count; layer++)
                {
                    var paint = layers[layer];
                    if (paint.Argb is int argb && (uint)argb >> 24 == 0) { continue; }
                    _glyphs.Add(mark with
                    {
                        GlyphId = paint.GlyphId,
                        Advance = layer == layers.Count - 1 ? advance : 0,
                        PaletteArgb = paint.Argb ?? 0,
                    });
                }
                pen += advance;
            }

            _clusters.Add(new(sourceStart + cluster.Start, cluster.Length, start, pen - start, first, _glyphs.Count - first));
        }
    }

    private static bool AddMetrics(FontFace face, Font font, ref double ascent, ref double descent, ref double lineGap)
    {
        double unit = (double)font.Size / face.UnitsPerEm;
        FontMetrics metrics = face.Metrics;
        if (metrics.LineHeight <= 0) { return false; }
        ascent = Math.Max(ascent, metrics.Ascender * unit);
        descent = Math.Max(descent, -metrics.Descender * unit);
        lineGap = Math.Max(lineGap, metrics.LineGap * unit);
        return true;
    }
}
