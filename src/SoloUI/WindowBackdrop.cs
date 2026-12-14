using System.Drawing;

namespace SoloUI;

/// <summary>Requested or effective desktop window backdrop values.</summary>
/// <param name="OpacityPercent">Background opacity from 0 (clear) to 100 (opaque).</param>
/// <param name="BlurPercent">Requested blur from 0 (off) to 100. With a system preset, a positive value means on.</param>
public readonly record struct WindowBackdrop(int OpacityPercent, int BlurPercent)
{
    /// <summary>Gets an opaque background with blur off.</summary>
    public static WindowBackdrop Opaque => new(100, 0);

    internal Color WithOpacity(Color color) => Color.FromArgb((color.A * OpacityPercent + 50) / 100, color);
}

/// <summary>Backdrop effects supported by a native showing.</summary>
/// <param name="Transparency">Whether the current desktop can composite a transparent background.</param>
/// <param name="Blur">Whether the desktop can blur behind the window and who controls the strength.</param>
/// <param name="TransparencyRequiresNewWindow">Whether changing the current showing's opacity needs a new window.</param>
public readonly record struct WindowBackdropSupport(bool Transparency, WindowBlurSupport Blur, bool TransparencyRequiresNewWindow = false);

/// <summary>How the native desktop controls backdrop blur.</summary>
public enum WindowBlurSupport
{
    /// <summary>No backdrop blur is available.</summary>
    Unavailable,
    /// <summary>The desktop supplies a blur preset which the application can switch on or off.</summary>
    SystemPreset,
    /// <summary>The application can change the strength of the blur.</summary>
    Adjustable,
}
