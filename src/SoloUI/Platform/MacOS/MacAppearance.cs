using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static class MacAppearance
{
    internal static SystemAppearance Read(nint application)
    {
        var appearance = Get(application, Selector("effectiveAppearance"));
        var name = Get(appearance, Selector("name"));
        using var dark = new MacString("NSAppearanceNameDarkAqua");
        using var contrast = new MacString("NSAppearanceNameAccessibilityHighContrastDarkAqua");
        bool isDark = Boolean(name, Selector("isEqualToString:"), dark.Handle) != 0
            || Boolean(name, Selector("isEqualToString:"), contrast.Handle) != 0;
        var color = Get(Class("NSColor"), Selector("controlAccentColor"));
        var space = Get(Class("NSColorSpace"), Selector("sRGBColorSpace"));
        color = Get(color, Selector("colorUsingColorSpace:"), space);
        return new(isDark, color == 0 ? Color.Empty : Color.FromArgb(Channel(color, "redComponent"),
            Channel(color, "greenComponent"), Channel(color, "blueComponent")));
    }

    private static int Channel(nint color, string selector) => (int)Math.Round(
        Math.Clamp(Number(color, Selector(selector)), 0, 1) * 255);
}