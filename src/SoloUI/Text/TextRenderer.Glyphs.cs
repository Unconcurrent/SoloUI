using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed partial class TextRenderer
{
    private void DrawGlyphs(Canvas canvas, ReadOnlySpan<TextRunGlyph> glyphs, float fontSize,
        double x, double baseline, uint color, TextCoverage.Plane? transfer, bool useGlyphColors = true, double glyphScale = 1)
    {
        float lastSize = fontSize;
        double scaledSurface = Scale * glyphScale;
        double physicalSize = fontSize * scaledSurface;
        Color previousColor = Color.Empty;
        uint pixel = color;
        var coverage = transfer;
        bool hasSelectedInk = canvas.HasSelectedTextInk;
        Rectangle bounds = canvas.RasterBounds;
        double baselineValue = canvas.PhysicalOrigin.AddY(baseline * Scale);
        double snappedBaseline = SnapGlyphBaseline(baselineValue);
        foreach (ref readonly TextRunGlyph glyph in glyphs)
        {
            Color ink = useGlyphColors ? glyph.Color : Color.Empty;
            if (useGlyphColors && glyph.PaletteArgb != 0)
            {
                var palette = Color.FromArgb(glyph.PaletteArgb);
                uint opacity = ink.IsEmpty ? color >> 24 : ink.A;
                ink = Color.FromArgb((int)PixelOperations.Multiply(palette.A, opacity), palette);
            }
            if (ink != previousColor)
            {
                previousColor = ink;
                pixel = ink.IsEmpty ? color : PixelOperations.Premultiply(ink);
                coverage = ink.IsEmpty ? transfer : TextCoverage.ForColor(ink);
            }
            if (pixel >> 24 == 0 && !hasSelectedInk) { continue; }
            if (glyph.FontSize != lastSize)
            {
                lastSize = glyph.FontSize;
                physicalSize = lastSize * scaledSurface;
            }
            double physicalX = canvas.PhysicalOrigin.AddX((x + (glyph.X * glyphScale)) * Scale);
            double integerX = QuantizeGlyphX(physicalX, out int phase);
            double physicalY = snappedBaseline + (glyph.Y * scaledSurface);
            double integerY = Math.Floor(physicalY);
            float verticalPhase = (float)(physicalY - integerY);
            if (verticalPhase == 1) { integerY++; verticalPhase = 0; }
            using var held = _glyphs.Acquire(glyph.Face, glyph.GlyphId, physicalSize, phase, verticalPhase);
            GlyphMask mask = held.Value;
            if (mask.RequiresVector)
            {
                _vectorPath.Clear();
                glyph.Face.GetOutline(glyph.GlyphId).Write(_vectorSink);
                DevicePoint position = new(integerX + ((double)phase / GlyphMaskCache.HorizontalPhases), integerY + verticalPhase);
                _vectorRasterizer.FillGlyph(canvas, _vectorPath, position, physicalSize / glyph.Face.UnitsPerEm, pixel, coverage);
            }
            else { BlendMask(canvas, mask, bounds, integerX, integerY, pixel, coverage); }
        }
    }

    internal static double SnapGlyphBaseline(double physical)
    {
        // Preserve wide geometry until clipping; only the fractional decision needs an integer result.
        double whole = Math.Floor(physical);
        return whole + LayoutRounding.RoundPhysical(physical - whole);
    }

    private static double QuantizeGlyphX(double x, out int phase)
    {
        double integer = Math.Floor(x);
        phase = LayoutRounding.RoundPhysical((x - integer) * GlyphMaskCache.HorizontalPhases);
        if (phase != GlyphMaskCache.HorizontalPhases) { return integer; }
        phase = 0;
        return integer + 1;
    }

    private static void BlendMask(Canvas canvas, GlyphMask mask, Rectangle bounds, double x, double y,
        uint color, TextCoverage.Plane? transfer)
    {
        double maskLeft = x + mask.Left;
        double maskTop = y + mask.Top;
        double left = Math.Max(bounds.Left, maskLeft);
        double top = Math.Max(bounds.Top, maskTop);
        double right = Math.Min(bounds.Right, maskLeft + mask.Width);
        double bottom = Math.Min(bounds.Bottom, maskTop + mask.Height);
        if (right <= left || bottom <= top) { return; }
        int start = (int)(left - maskLeft);
        int row = (int)(top - maskTop);
        var visible = Rectangle.FromLTRB((int)left, (int)top, (int)right, (int)bottom);
        canvas.BlendGlyphMask(visible, mask.Pixels[((row * mask.Width) + start)..], mask.Width, color, transfer);
    }
}
