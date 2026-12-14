using SoloUI.Terminal.Configuration;
using System.Drawing;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal;

internal sealed record TerminalProfile
{
    internal const float LogicalUnitsPerPoint = 96f / 72;

    internal string FontFamily { get; init; } = TerminalAppearance.Default.FontFamily;
    internal float FontSizePoints { get; init; } = TerminalAppearance.Default.FontSize / LogicalUnitsPerPoint;
    internal float FontSize => LogicalFontSize(FontSizePoints);
    internal static float LogicalFontSize(float points) => points * LogicalUnitsPerPoint;
    internal Color Foreground { get; init; } = TerminalAppearance.Default.Foreground;
    private Color? _background;
    internal bool UsesDefaultWindowsBackground => _background is null && OperatingSystem.IsWindows();

    internal Color Background
    {
        get => _background ?? (UsesDefaultWindowsBackground
            ? WindowsTerminalStyle.PaneBackground(Backdrop).Color : TerminalAppearance.Default.Background);
        init => _background = value;
    }
    internal WindowBackdrop Backdrop { get; init; } = WindowBackdrop.Opaque;
    internal Color SelectionForeground { get; init; } = TerminalAppearance.Default.SelectionForeground;
    internal Color SelectionBackground { get; init; } = TerminalAppearance.Default.SelectionBackground;
    internal IReadOnlyList<Color> Palette { get; init; } = TerminalAppearance.Default.Palette;
    internal string? Shell { get; init; }
    internal IReadOnlyList<string>? ShellArguments { get; init; }
    internal string? DefaultShell { get; init; }
    internal string? WorkingDirectory { get; init; }
    internal StartingDirectoryMode StartingDirectoryMode { get; init; }
    internal string? ManualDirectory { get; init; }
    internal TerminalActions Actions { get; init; } = new();
    internal DirectoryTabNames TabNames { get; init; } = new();
    internal TerminalExitBehavior ExitBehavior { get; init; } = TerminalExitBehavior.CloseOnSuccess;
    internal TerminalLaunchBehavior LaunchBehavior { get; init; } = TerminalLaunchBehavior.NewInstance;

    internal TerminalAppearance Appearance => new()
    {
        FontFamily = FontFamily,
        FontSize = FontSize,
        Foreground = Foreground,
        Background = _background ?? TerminalAppearance.Default.Background,
        SelectionForeground = SelectionForeground,
        SelectionBackground = SelectionBackground,
        Palette = Palette,
    };
}

internal enum StartingDirectoryMode { Inherited, Manual }
internal enum TerminalExitBehavior { KeepOpen, CloseOnSuccess, AlwaysClose }

internal enum TerminalLaunchBehavior { NewTab, NewInstance }
