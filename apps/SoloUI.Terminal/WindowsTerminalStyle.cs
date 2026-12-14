using System.Drawing;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;
using SoloUI.Drawing;

namespace SoloUI.Terminal;

internal static class WindowsTerminalStyle
{
    private static readonly Color _caption = Color.FromArgb(37, 38, 40);

    internal static Theme Theme { get; } = SoloUI.Theme.Black with
    {
        WindowSurface = _caption,
        Card = _caption,
        Border = Color.FromArgb(67, 67, 68),
        MutedForeground = Color.FromArgb(231, 231, 233),
    };

    private static Color TerminalBackground { get; } = Color.FromArgb(59, 59, 59);

    internal static RelativeLinearGradient CaptionGradient { get; } =
        new(new(0, 0), new(0, 1), Color.FromArgb(41, 42, 44), Color.FromArgb(34, 35, 37));

    private static RelativeLinearGradient TerminalGradient { get; } =
        new(new(0, 0), new(0, 1), Color.FromArgb(60, 60, 60), Color.FromArgb(58, 58, 58));

    internal static (Color Color, RelativeLinearGradient? Gradient) PaneBackground(WindowBackdrop backdrop) =>
        backdrop == WindowBackdrop.Opaque ? (TerminalBackground, TerminalGradient) : (TerminalAppearance.Default.Background, null);

    internal static TabHeaderAppearance Headers { get; } = new()
    {
        Inactive = TabFace(Color.FromArgb(46, 47, 49), Color.FromArgb(39, 40, 42)),
        Hovered = TabFace(Color.FromArgb(55, 56, 59), Color.FromArgb(46, 47, 49)),
        Selected = TabFace(Color.FromArgb(68, 69, 71), Color.FromArgb(60, 61, 63)),
        Outline = Color.FromArgb(75, 76, 78),
        CornerRadius = 6,
        TopInset = 4,
        SideInset = 2.5f,
        SelectionLineHeight = 3,
        SelectionLineAtBottom = true,
        SelectionLineColor = Color.FromArgb(16, 150, 242),
        RunningIndicatorWidth = 12,
    };

    private static RelativeLinearGradient TabFace(Color top, Color bottom) => new(new(0, 0), new(0.06f, 1), top, bottom);
}
