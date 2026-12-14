using System.Drawing;

namespace SoloUI.Platform.MacOS;

internal static class MacThemes
{
    private static readonly ThemeMetrics _metrics = ShippedThemes.Metrics with
    {
        CornerRadius = 6,
        ControlHeight = 28,
        FocusRingWidth = 3,
        FocusRingOffset = 0,
        RoundedOuterFocus = true,
    };

    private static readonly Theme _light = Theme.White with
    {
        WindowSurface = Color.FromArgb(236, 236, 236),
        Foreground = Color.FromArgb(30, 30, 30),
        Card = Color.FromArgb(244, 244, 244),
        CardForeground = Color.FromArgb(30, 30, 30),
        Popover = Color.FromArgb(250, 250, 250),
        PopoverForeground = Color.FromArgb(30, 30, 30),
        Secondary = Color.White,
        SecondaryForeground = Color.FromArgb(30, 30, 30),
        Muted = Color.FromArgb(227, 227, 227),
        Border = Color.FromArgb(206, 206, 206),
        Input = Color.FromArgb(171, 171, 171),
        Metrics = _metrics,
    };

    private static readonly Theme _dark = Theme.Black with
    {
        WindowSurface = Color.FromArgb(37, 37, 37),
        Background = Color.FromArgb(30, 30, 30),
        Foreground = Color.FromArgb(234, 234, 234),
        Card = Color.FromArgb(47, 47, 47),
        CardForeground = Color.FromArgb(234, 234, 234),
        Popover = Color.FromArgb(47, 47, 47),
        PopoverForeground = Color.FromArgb(234, 234, 234),
        Secondary = Color.FromArgb(66, 66, 66),
        SecondaryForeground = Color.FromArgb(234, 234, 234),
        Muted = Color.FromArgb(45, 45, 45),
        Border = Color.FromArgb(70, 70, 70),
        Input = Color.FromArgb(99, 99, 99),
        Metrics = _metrics,
    };

    internal static Theme ForAppearance(SystemAppearance appearance)
    {
        var theme = appearance.IsDark ? _dark : _light;
        var accent = appearance.Accent.IsEmpty ? theme.Accent : appearance.Accent;
        var ink = Theme.ReadableInk(accent);
        return theme with
        {
            Accent = accent,
            AccentForeground = ink,
            Primary = accent,
            PrimaryForeground = ink,
            Ring = Color.FromArgb(183, accent),
        };
    }
}

