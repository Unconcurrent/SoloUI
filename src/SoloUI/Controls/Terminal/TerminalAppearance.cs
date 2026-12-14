using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

/// <summary>Supplies the font and colors for a terminal control.</summary>
public sealed class TerminalAppearance
{
    private static readonly IReadOnlyList<Color> _defaultPalette = Array.AsReadOnly(Array.ConvertAll(new[]
    {
        0x000000, 0xCC0403, 0x19CB00, 0xCECB00, 0x0D73CC, 0xCB1ED1, 0x0DCDCD, 0xFFFFFF,
        0x767676, 0xF2201F, 0x23FD00, 0xFFFD00, 0x1A8FFF, 0xFD28FF, 0x14FFFF, 0xFFFFFF,
    }, Rgb));
    internal static TerminalAppearance Default { get; } = new();

    /// <summary>Gets the font family used for terminal cells.</summary>
    public string FontFamily { get; init; } = "JetBrains Mono";

    /// <summary>Gets the font size in SoloUI logical units.</summary>
    public float FontSize { get; init; } = 11 * (96f / 72);

    /// <summary>Gets the default text color.</summary>
    public Color Foreground { get; init; } = Color.White;

    /// <summary>Gets the default background color.</summary>
    public Color Background { get; init; } = Rgb(0x171615);

    /// <summary>Gets an optional pane-relative gradient for the default background.</summary>
    /// <remarks>Explicit background changes and a translucent backdrop use the solid background colour.</remarks>
    public RelativeLinearGradient? BackgroundGradient { get; init; }

    /// <summary>Gets the text color for selected cells.</summary>
    public Color SelectionForeground { get; init; } = Rgb(0x171615);

    /// <summary>Gets the background color for selected cells.</summary>
    public Color SelectionBackground { get; init; } = Rgb(0xFCFCFC);

    /// <summary>Gets the sixteen colors used by the terminal's basic indexed palette.</summary>
    public IReadOnlyList<Color> Palette { get; init; } = _defaultPalette;

    private static Color Rgb(int value) => Color.FromArgb(unchecked((int)0xFF000000) | value);
}
