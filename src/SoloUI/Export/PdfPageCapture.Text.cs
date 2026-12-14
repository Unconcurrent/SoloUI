using System.Drawing;
using System.Text;
using OneFont.Unicode;
using SoloUI.Drawing;
using SoloUI.Text;
using static SoloUI.Export.PdfObjects;

namespace SoloUI.Export;

internal sealed partial class PdfPageCapture
{
    internal override void DrawLine(Canvas canvas, ReadOnlySpan<char> source, ReadOnlySpan<TextRunGlyph> glyphs,
        ReadOnlySpan<TextRunCluster> clusters, double x, double top, double baseline, double width, double height,
        uint ink, bool trimmed, double horizontalScale = 1, string? originalText = null)
    {
        Rectangle clip = canvas.ExportBounds;
        if (clip.IsEmpty || glyphs.IsEmpty || ink >> 24 == 0) { return; }
        double scale = canvas.Scale;
        double left = canvas.PhysicalOrigin.AddX(x * scale);
        double y = canvas.PhysicalOrigin.AddY(top * scale);
        if (_flowSlice is { } slice)
        {
            // A fractional line edge can touch both pixel clips. Its semantic text belongs to one page.
            double center = y + height * scale / 2;
            if (center < slice.Top || center >= slice.Bottom) { return; }
        }
        var lineRegion = RectangleF.Intersect(clip,
            new RectangleF((float)left, (float)y, (float)(width * scale), (float)(height * scale)));
        if (lineRegion.Width <= 0 || lineRegion.Height <= 0) { return; }
        AddLink(lineRegion);

        List<VisibleCluster> visible = VisibleClusters(source, clusters, clip, left, horizontalScale * scale,
            trimmed, out bool replaceLine);
        if (visible.Count == 0) { return; }

        BeginClip(clip);
        if (replaceLine)
        {
            string logical = string.Concat(visible.OrderBy(static item => item.Run.Start).Select(static item => item.Text));
            string text = Unicode(logical, bom: true);
            Command($"/Span << /ActualText <{text}> >> BDC");
        }

        var placement = new LinePlacement(left, canvas.PhysicalOrigin.AddY(baseline * scale), scale, horizontalScale, ink);
        int textStart = _content.Length;
        WriteClusters(glyphs, visible, placement, replaceLine);
        if (replaceLine)
        {
            // Start extraction at this line's geometry, even when its first text is in a nested directional Form.
            _textForms.Add((clip, _content.ToString(textStart, _content.Length - textStart)));
            _content.Length = textStart;
            Command($"/T{_textForms.Count} Do");
        }
        if (replaceLine) { _content.Append("EMC\n"); }
        _content.Append("Q\n");
    }

    private static List<VisibleCluster> VisibleClusters(ReadOnlySpan<char> source, ReadOnlySpan<TextRunCluster> clusters,
        Rectangle clip, double left, double advanceScale, bool trimmed, out bool replaceLine)
    {
        List<VisibleCluster> visible = [];
        replaceLine = false;
        int previous = -1;
        foreach (ref readonly var cluster in clusters)
        {
            if (cluster.GlyphCount == 0) { continue; }
            double start = left + cluster.X * advanceScale;
            double end = start + Math.Max(1, cluster.Advance * advanceScale);
            if (start >= clip.Right || end <= clip.Left) { continue; }
            string text = cluster.Start >= source.Length ? (trimmed ? "…" : string.Empty) :
                source.Slice(cluster.Start, Math.Min(cluster.Length, source.Length - cluster.Start)).ToString();
            bool rtl = IsRightToLeft(text);
            replaceLine |= rtl || cluster.Start < previous;
            visible.Add(new(cluster, text, rtl));
            previous = cluster.Start;
        }
        return visible;
    }

    private void WriteClusters(ReadOnlySpan<TextRunGlyph> glyphs, List<VisibleCluster> visible, LinePlacement placement,
        bool replaceLine)
    {
        double? previousRtl = null;
        bool inlineText = false;
        for (int i = 0; i < visible.Count; i++)
        {
            var (cluster, text, rtl) = visible[i];
            if (!inlineText && previousRtl.HasValue && text == " ")
            {
                int end = EndOfSpaces(visible, i);
                if (end < visible.Count)
                {
                    (cluster, text, rtl) = visible[end];
                    text = new string(' ', end - i) + text;
                    previousRtl = null;
                    i = end;
                }
            }
            if (!rtl && text.Length > 0 && text != " " && cluster.GlyphCount == 1)
            {
                // A Form breaks text grouping. Carry its preceding blank with the adjacent glyph,
                // so a reader does not throw away the authored boundary space as trailing whitespace.
                int firstSpace = i + 1;
                int end = EndOfSpaces(visible, firstSpace);
                if (end > firstSpace && end < visible.Count && visible[end].RightToLeft)
                {
                    text += new string(' ', end - firstSpace);
                    i = end - 1;
                }
            }
            bool replaceCluster = !replaceLine && cluster.GlyphCount > 1 && text.Length != 0;
            inlineText |= !rtl && text.Length > 0;
            if (replaceCluster) { Command($"/Span << /ActualText <{Unicode(text, bom: true)}> >> BDC"); }
            double? prior = previousRtl;
            previousRtl = null;
            for (int index = 0; index < cluster.GlyphCount; index++)
            {
                var glyph = glyphs[cluster.FirstGlyph + index];
                var rtlX = WriteGlyph(glyph, index == 0 ? text : string.Empty, placement, rtl && index == 0, prior);
                previousRtl ??= rtlX;
            }
            if (replaceCluster) { _content.Append("EMC\n"); }
        }
    }

    private static int EndOfSpaces(List<VisibleCluster> visible, int start)
    {
        while (start < visible.Count && visible[start].Text == " ") { start++; }
        return start;
    }

    private double? WriteGlyph(TextRunGlyph glyph, string text, LinePlacement at, bool rtl, double? prior)
    {
        if (glyph.PaletteArgb != 0) { throw Unsupported("The PDF target does not yet support color font layers."); }
        PdfFont font = _document.Font(glyph.Face, PageNumber, ControlName);
        int code = font.Code(glyph.GlyphId, text);
        double glyphX = at.Left + glyph.X * at.Scale * at.HorizontalScale;
        double glyphY = at.Baseline + glyph.Y * at.Scale;
        double size = glyph.FontSize * at.Scale;
        SetColor(glyph.Color.IsEmpty ? at.Ink : PixelOperations.Premultiply(glyph.Color));
        if (!rtl)
        {
            Command($"BT /F{font.Number} {Number(size)} Tf");
            Command($"{Number(at.HorizontalScale)} 0 0 -1 {Number(glyphX)} {Number(glyphY)} Tm <{code:X4}> Tj ET");
            return null;
        }

        double horizontalSize = size * at.HorizontalScale;
        double advance = prior is { } earlier && glyphX > earlier
            ? (earlier - glyphX) / horizontalSize : -font.Advance(glyph.GlyphId);
        int form = _document.DirectionalForm(font, code, text, advance);
        _forms.Add(form);
        Command($"q {Number(horizontalSize)} 0 0 {Number(-size)} {Number(glyphX)} {Number(glyphY)} cm /G{form} Do Q");
        return glyphX;
    }

    private static bool IsRightToLeft(string text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (rune.Value >= 0x0590 && Bidi.IsRtl(Bidi.GetClass(rune.Value))) { return true; }
        }
        return false;
    }

    private readonly record struct VisibleCluster(TextRunCluster Run, string Text, bool RightToLeft);
    private readonly record struct LinePlacement(double Left, double Baseline, double Scale, double HorizontalScale, uint Ink);
}
