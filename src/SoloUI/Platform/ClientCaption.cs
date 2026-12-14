using System.Drawing;

namespace SoloUI.Platform;

internal enum ClientCaptionAppearance { Portable, Breeze, Gnome }

// The two lists use the desktop's physical left-to-right order. Each character
// represents a known caption operation; providers never supply display text.
internal readonly record struct ClientCaptionStyle(ClientCaptionAppearance Appearance, string Left, string Right,
    BreezeCaption? Breeze = null)
{
    internal static ClientCaptionStyle Default => new(ClientCaptionAppearance.Portable, "MS", "IAX");
}

internal readonly record struct CaptionColors(Color Background, Color Foreground);

internal readonly record struct BreezeCaption(CaptionColors Active, CaptionColors Inactive, Color Warning,
    float ButtonSize, bool OutlineClose, bool Gradient)
{
    internal static BreezeCaption Default => new(
        new(Color.FromArgb(222, 224, 226), Color.FromArgb(35, 38, 41)),
        new(Color.FromArgb(239, 240, 241), Color.FromArgb(35, 38, 41)),
        Color.FromArgb(218, 68, 83), 24, false, false);

    internal const float ButtonGap = 5;
    internal const float SideMargin = 5;
    internal float CaptionHeight => Math.Max(18, ButtonSize) + 8;
    internal CaptionColors Colors(bool active) => active ? Active : Inactive;

    internal static Color AdjustValue(Color color, float factor)
    {
        int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
        if (maximum == 0) { return color; }
        int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
        float requested = maximum * factor;
        float value = Math.Min(255, requested);
        float saturation = Math.Max(0, 255f * (maximum - minimum) / maximum - (requested - value));
        float distance = value * saturation / 255;
        return Color.FromArgb(Channel(color.R), Channel(color.G), Channel(color.B));

        int Channel(int channel) => maximum == minimum ? (int)MathF.Round(value)
            : (int)MathF.Round(value - distance * (maximum - channel) / (maximum - minimum));
    }
}

[Flags]
internal enum ClientCaptionActions { None = 0, Minimize = 1, Maximize = 2, Menu = 4, Standard = Minimize | Maximize | Menu }

internal readonly record struct ClientCaption(ClientCaptionStyle Style, ClientCaptionActions Actions,
    bool? OnAllDesktops = null, bool RoundTopCorners = false);
