using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI;

/// <summary>The White and Black palettes and default metrics of SPECIFICATION.md section 11, the only place they are written.</summary>
internal static class ShippedThemes
{
    internal const float LightActionBusyAmount = 0.15f;

    /// <summary>Gets the default metrics shared by the shipped themes.</summary>
    public static ThemeMetrics Metrics { get; } = new()
    {
        LineHeight = 18,
        MonospaceLineHeight = 20,
        SpacingUnit = 4,
        CornerRadius = 0,
        BorderWidth = 1,
        FocusRingWidth = 1,
        FocusRingOffset = 2,
        ControlHeight = 26,
        RowHeight = 22,
        MenuItemHeight = 24,
        TitleBarHeight = 30,
        MenuBarHeight = 28,
        ToolbarHeight = 34,
        TabHeight = 35,
        StatusBarHeight = 22,
        ScrollBarSize = 12,
        IconSize = 16,
        SmallIconSize = 14,
        IconGap = 6,
        ItemGap = 8,
        ButtonPadding = 12,
        FieldPadding = 8,
        ContentPadding = 16,
        PopupPadding = 4,
        Indent = 16,
    };

    /// <summary>Gets the light theme.</summary>
    public static Theme White { get; } = new()
    {
        Background = Rgb(0xFFFFFF),
        Foreground = Rgb(0x3B3B3B),
        Card = Rgb(0xF8F8F8),
        CardForeground = Rgb(0x3B3B3B),
        Popover = Rgb(0xFFFFFF),
        PopoverForeground = Rgb(0x3B3B3B),
        Primary = Rgb(0x005FB8),
        PrimaryForeground = Rgb(0xFFFFFF),
        Secondary = Rgb(0xE5E5E5),
        SecondaryForeground = Rgb(0x3B3B3B),
        Muted = Rgb(0xF3F3F3),
        MutedForeground = Rgb(0x616161),
        Accent = Rgb(0x005FB8),
        AccentForeground = Rgb(0xFFFFFF),
        Destructive = Rgb(0xC42B1C),
        DestructiveForeground = Rgb(0xFFFFFF),
        Warning = Rgb(0xBF8803),
        WarningForeground = Rgb(0x1F1F1F),
        Border = Rgb(0xE5E5E5),
        Input = Rgb(0xA0A0A0),
        Ring = Rgb(0x005FB8),
        Selection = Rgb(0xBBD8F3),
        SelectedTextBackground = Rgb(0x379DD2),
        SelectedTextForeground = Rgb(0x101820),
        HasShippedSelectedTextForeground = true,
        HoverAmount = 0.12f,
        PressedAmount = 0.22f,
        BusyAmount = 0.35f,
        DisabledAmount = 0.60f,
        DisabledTextAmount = 0.55f,
        InactiveSelectionAmount = 0.25f,
        Font = new Font("Inter", 13),
        SmallFont = new Font("Inter", 12),
        TitleFont = new Font("Inter", 14, weight: 600),
        SectionHeaderFont = new Font("Inter", 11, weight: 600),
        MonospaceFont = new Font("JetBrains Mono", 13),
        PopoverShadow = new RectangleShadow(new PointF(0, 4), 12, Color.FromArgb(64, 0, 0, 0)),
        DialogShadow = new RectangleShadow(new PointF(0, 8), 24, Color.FromArgb(64, 0, 0, 0)),
        Metrics = Metrics,
    };

    /// <summary>Gets the dark theme.</summary>
    public static Theme Black { get; } = White with
    {
        Background = Rgb(0x1F1F1F),
        Foreground = Rgb(0xCCCCCC),
        Card = Rgb(0x181818),
        CardForeground = Rgb(0xCCCCCC),
        Popover = Rgb(0x222222),
        PopoverForeground = Rgb(0xCCCCCC),
        Primary = Rgb(0x0078D4),
        PrimaryForeground = Rgb(0xFFFFFF),
        Secondary = Rgb(0x313131),
        SecondaryForeground = Rgb(0xCCCCCC),
        Muted = Rgb(0x2A2A2A),
        MutedForeground = Rgb(0x9D9D9D),
        Accent = Rgb(0x0078D4),
        AccentForeground = Rgb(0xFFFFFF),
        Destructive = Rgb(0xC42B1C),
        DestructiveForeground = Rgb(0xFFFFFF),
        Warning = Rgb(0xCCA700),
        WarningForeground = Rgb(0x1F1F1F),
        Border = Rgb(0x2B2B2B),
        Input = Rgb(0x505050),
        Ring = Rgb(0x0078D4),
        Selection = Rgb(0x0C4064),
        SelectedTextBackground = Rgb(0x3DAEE9),
        SelectedTextForeground = Rgb(0x101820),
        HasShippedSelectedTextForeground = true,
    };

    /// <summary>
    /// Gets the theme instance that means "follow the system". Windows recognise it by reference, so a theme derived from
    /// it with <see langword="with"/> is a new, fixed theme.
    /// </summary>
    public static Theme Default { get; } = White with { };

    private static Color Rgb(int rgb) => Color.FromArgb(0xFF, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
}
