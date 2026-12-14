using System.Drawing;
using System.Net;
using System.Text;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Text;
using static SoloUI.Export.HtmlDocument;

namespace SoloUI.Export;

internal sealed partial class HtmlPageCapture
{
    internal override void DrawLine(Canvas canvas, ReadOnlySpan<char> source, ReadOnlySpan<TextRunGlyph> glyphs,
        ReadOnlySpan<TextRunCluster> clusters, double x, double top, double baseline, double width, double height,
        uint ink, bool trimmed, double horizontalScale = 1, string? originalText = null)
    {
        Rectangle clip = canvas.ExportBounds;
        if (clip.IsEmpty || glyphs.IsEmpty || ink >> 24 == 0) { return; }
        double scale = canvas.Scale;
        var left = canvas.PhysicalOrigin.AddX(x * scale);
        var y = canvas.PhysicalOrigin.AddY(top * scale);
        var baselineY = canvas.PhysicalOrigin.AddY(baseline * scale);
        var line = RectangleF.Intersect(clip, new((float)left, (float)y, (float)(width * scale), (float)(height * scale)));
        if (line.Width <= 0 || line.Height <= 0) { return; }

        CloseDrawing();
        Append($"<div class=\"line\" style=\"{CssBox(clip.X, clip.Y, clip.Width, clip.Height)}\">");
        var run = new StringBuilder();
        StringBuilder? label = Control is LinkLabel { LinkUri: not null } ? new() : null;
        TextRunGlyph previous = default;
        double runX = 0;
        int priorEnd = -1;
        double advanceScale = horizontalScale * scale;
        foreach (ref readonly var cluster in clusters)
        {
            double clusterX = left + cluster.X * advanceScale;
            if (cluster.GlyphCount == 0 || clusterX >= clip.Right ||
                clusterX + Math.Max(1, cluster.Advance * advanceScale) <= clip.Left) { continue; }
            ReadOnlySpan<char> text = cluster.Start >= source.Length
                ? (trimmed ? "…" : ReadOnlySpan<char>.Empty)
                : source.Slice(cluster.Start, Math.Min(cluster.Length, source.Length - cluster.Start));
            if (text.IsEmpty) { continue; }
            ref readonly var glyph = ref glyphs[cluster.FirstGlyph];
            foreach (ref readonly var item in glyphs.Slice(cluster.FirstGlyph, cluster.GlyphCount))
            {
                if (item.PaletteArgb != 0) { throw Unsupported("HTML export does not support color font layers."); }
            }
            if (run.Length == 0 || priorEnd != cluster.Start || !MatchStyle(in previous, in glyph))
            {
                RenderRun(run, previous, runX, baselineY - clip.Top, scale, horizontalScale, ink);
                previous = glyph;
                runX = clusterX - clip.Left;
            }
            run.Append(text);
            label?.Append(text);
            priorEnd = cluster.Start + cluster.Length;
        }
        RenderRun(run, previous, runX, baselineY - clip.Top, scale, horizontalScale, ink);
        // Positioned lines are outside normal flow. The break keeps successive lines distinct in browser selection.
        _content.Append("</div><br>");
        AddLink(line, label?.ToString());
    }

    private void RenderRun(StringBuilder run, TextRunGlyph glyph, double x, double baseline, double scale,
        double horizontalScale, uint ink)
    {
        if (run.Length == 0) { return; }
        int font = document.Font(glyph.Face, pageNumber, ControlName);
        double size = glyph.FontSize * (double)scale;
        uint pixel = glyph.Color.IsEmpty ? ink : PixelOperations.Premultiply(glyph.Color);
        string position = $"left:{Number(x)}px;top:{Number(baseline - size)}px";
        string style = $"font:{Number(size)}px/1 export{font};color:{ColorValue(pixel)}";
        if (horizontalScale != 1) { style += $";transform-origin:0 0;transform:scaleX({Number(horizontalScale)})"; }
        Append($"<span class=\"run\" style=\"{position};{style}\">{WebUtility.HtmlEncode(run.ToString())}</span>");
        run.Clear();
    }

    private static bool MatchStyle(in TextRunGlyph a, in TextRunGlyph b) =>
        ReferenceEquals(a.Face, b.Face) && a.FontSize == b.FontSize && a.Color == b.Color;
}
