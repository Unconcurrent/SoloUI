namespace SoloUI.Input;

/// <summary>The modifier keys held during an input event. Values combine.</summary>
[Flags]
public enum KeyModifiers
{
    /// <summary>No modifier is held.</summary>
    None = 0,

    /// <summary>Either Shift key is held.</summary>
    Shift = 1,

    /// <summary>Either Control key is held.</summary>
    Control = 2,

    /// <summary>Either Alt key, Option on macOS, is held.</summary>
    Alt = 4,

    /// <summary>Either Windows, Command or Super key is held.</summary>
    Meta = 8,

    /// <summary>
    /// In a <see cref="Shortcut"/>, the platform's primary shortcut modifier: Ctrl on Windows and Linux, Command on macOS.
    /// Key events never carry it; they report the actual key.
    /// </summary>
    Primary = 16,
}
