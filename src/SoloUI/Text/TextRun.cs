using System.Drawing;
using OneFont;

namespace SoloUI.Text;

internal sealed class TextRun(
    int length, TextRunGlyph[] glyphs, TextRunCluster[] clusters, double width, double ascent, double descent, double lineGap)
{
    internal int Length { get; } = length;
    internal ReadOnlySpan<TextRunGlyph> Glyphs => glyphs;
    internal ReadOnlySpan<TextRunCluster> Clusters => clusters;
    internal double Width { get; } = width;
    internal double Ascent { get; } = ascent;
    internal double Descent { get; } = descent;
    internal double NaturalLineHeight { get; } = ascent + descent + lineGap;
}

internal readonly record struct TextRunGlyph(FontFace Face, int GlyphId, int SourceCluster, double X, double Y, double Advance,
    float FontSize, Color Color, int PaletteArgb = 0)
{
    internal const int EstimatedBytes = 80;
}
internal readonly record struct TextRunCluster(int Start, int Length, double X, double Advance, int FirstGlyph, int GlyphCount);
