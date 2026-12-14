using SoloUI.Input;

namespace SoloUI;

/// <summary>A key with modifiers that runs a command from anywhere in a window, such as Ctrl+S for Save.</summary>
/// <remarks>
/// Use <see cref="KeyModifiers.Primary"/> for the platform's main shortcut modifier, so <c>new Shortcut(Key.S,
/// KeyModifiers.Primary)</c> is Ctrl+S on Windows and Linux and Command+S on macOS. Shortcuts name keys, never produced
/// characters, so they work on every keyboard layout (see <see cref="Key"/>).
/// </remarks>
public readonly record struct Shortcut
{
    private const KeyModifiers _known =
        KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta | KeyModifiers.Primary;

    /// <summary>Creates a shortcut.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">The modifiers that must be held, exactly.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is None or unknown, or a modifier is unknown.</exception>
    public Shortcut(Key key, KeyModifiers modifiers)
    {
        if (key == Key.None || !Enum.IsDefined(key))
        {
            throw new ArgumentOutOfRangeException(nameof(key), key, "A shortcut needs a known key.");
        }

        if ((modifiers & ~_known) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(modifiers), modifiers, "Unknown modifier.");
        }

        Key = key;
        Modifiers = modifiers;
    }

    /// <summary>Gets the key.</summary>
    public Key Key { get; }

    /// <summary>Gets the modifiers, possibly including <see cref="KeyModifiers.Primary"/>.</summary>
    public KeyModifiers Modifiers { get; }

    /// <summary>Gets the platform's main shortcut modifier.</summary>
    internal static KeyModifiers PrimaryModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Gets the modifiers a key event must carry, with Primary resolved for this platform.</summary>
    internal KeyModifiers Resolved =>
        (Modifiers & KeyModifiers.Primary) == 0
            ? Modifiers
            : (Modifiers & ~KeyModifiers.Primary) | PrimaryModifier;

    /// <summary>Returns the shortcut as menus show it: Ctrl+Shift+S, or symbols such as ⇧⌘S on macOS.</summary>
    /// <returns>The display text, with modifier names from <see cref="Strings"/>.</returns>
    public override string ToString()
    {
        var modifiers = Resolved;
        var key = KeyName(Key);
        if (OperatingSystem.IsMacOS())
        {
            // macOS orders its modifier symbols Control, Option, Shift, Command, with no separator.
            return string.Concat(
                (modifiers & KeyModifiers.Control) != 0 ? "⌃" : string.Empty,
                (modifiers & KeyModifiers.Alt) != 0 ? "⌥" : string.Empty,
                (modifiers & KeyModifiers.Shift) != 0 ? "⇧" : string.Empty,
                (modifiers & KeyModifiers.Meta) != 0 ? "⌘" : string.Empty) + key;
        }

        return string.Concat(
            (modifiers & KeyModifiers.Control) != 0 ? Strings.ControlKey + "+" : string.Empty,
            (modifiers & KeyModifiers.Alt) != 0 ? Strings.AltKey + "+" : string.Empty,
            (modifiers & KeyModifiers.Shift) != 0 ? Strings.ShiftKey + "+" : string.Empty,
            (modifiers & KeyModifiers.Meta) != 0 ? Strings.MetaKey + "+" : string.Empty) + key;
    }

    // Key labels come from Strings, so applications can translate them.
    private static string KeyName(Key key) => Strings.GetKeyName(key);
}
