using System.Drawing;
using SoloUI.Text;
using Font = SoloUI.Text.Font;

namespace SoloUI.Drawing;

public sealed partial class Canvas
{
    /// <summary>Draws text inside logical bounds, using the surface theme's proportional line height.</summary>
    /// <param name="text">The source text; wrapping and trimming retain grapheme boundaries.</param>
    /// <param name="font">The font request, resolved through the application's fallback chain.</param>
    /// <param name="bounds">The logical text rectangle, which also clips the result.</param>
    /// <param name="color">The straight-alpha encoded-sRGB text colour.</param>
    /// <param name="horizontalAlignment">Start, Center or End within the bounds; Stretch is invalid.</param>
    /// <param name="verticalAlignment">Start, Center or End within the bounds; Stretch is invalid.</param>
    /// <param name="wrapping">Whether to wrap paragraphs at the available width.</param>
    /// <param name="trimming">Whether to replace an overflowing suffix with an ellipsis.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside painting or has no surface text context.</exception>
    /// <exception cref="ArgumentNullException">The text or font is null.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Bounds or a layout mode is invalid.</exception>
    public void DrawString(string text, Font font, RectangleF bounds, Color color,
        Alignment horizontalAlignment = Alignment.Start, Alignment verticalAlignment = Alignment.Start,
        TextWrapping wrapping = TextWrapping.NoWrap, TextTrimming trimming = TextTrimming.None)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        TextRenderer renderer = TextContext;
        TextLayoutOptions options = renderer.ShortcutOptions(font, bounds.Width, wrapping, trimming, horizontalAlignment);
        renderer.DrawString(this, text, font, bounds, color, options, verticalAlignment);
    }

    /// <summary>Draws unwrapped text, fitting overflowing horizontal ink inside the bounds.</summary>
    /// <remarks>Preserves glyph proportions and the ordinary baseline and clip. This is useful for fixed-width text cells.</remarks>
    /// <param name="text">The source text.</param>
    /// <param name="font">The font request.</param>
    /// <param name="bounds">The logical text rectangle.</param>
    /// <param name="color">The straight-alpha encoded-sRGB text colour.</param>
    public void DrawStringFitted(string text, Font font, RectangleF bounds, Color color)
    {
        EnsurePainting();
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        TextContext.DrawStringFitted(this, text, font, bounds, color);
    }

    internal bool HasWideGlyphInk(string text, Font font, in RectangleF cell) => TextContext.HasWideGlyphInk(this, text, font, cell);

    /// <summary>Measures logical text with the same theme metrics and shared cache used by DrawString.</summary>
    /// <param name="text">The text to measure.</param>
    /// <param name="font">The font request.</param>
    /// <param name="available">Nonnegative logical available dimensions; positive infinity is allowed.</param>
    /// <param name="wrapping">Whether to wrap paragraphs at the available width.</param>
    /// <returns>The logical width and complete line height extent.</returns>
    /// <exception cref="InvalidOperationException">The canvas is outside painting or has no surface text context.</exception>
    /// <exception cref="ArgumentNullException">The text or font is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Available size or wrapping is invalid.</exception>
    public SizeF MeasureString(string text, Font font, SizeF available, TextWrapping wrapping = TextWrapping.NoWrap)
    {
        EnsurePainting();
        return TextContext.Measure(text, font, available, wrapping);
    }

    /// <summary>Draws an immutable prepared layout at a logical origin, without reshaping it.</summary>
    /// <param name="layout">The scale-independent layout snapshot.</param>
    /// <param name="origin">The layout's logical top-left corner.</param>
    /// <param name="color">The straight-alpha encoded-sRGB text colour.</param>
    /// <exception cref="InvalidOperationException">The canvas is outside painting or has no surface text context.</exception>
    /// <exception cref="ArgumentNullException">The layout is null.</exception>
    /// <exception cref="ArgumentException">The colour is Empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An origin coordinate is non-finite.</exception>
    public void DrawTextLayout(TextLayout layout, PointF origin, Color color)
    {
        EnsurePainting();
        TextContext.DrawLayout(this, layout, origin, color);
    }

    internal void DrawTransientCaption(ReadOnlySpan<char> text, Font font, RectangleF bounds, Color color, TextLayoutBuffer workspace)
    {
        EnsurePainting();
        TextContext.DrawTransient(this, text, font, bounds, color, workspace);
    }

    private TextRenderer TextContext => Text
        ?? throw new InvalidOperationException("The canvas has no surface text renderer.");
}
