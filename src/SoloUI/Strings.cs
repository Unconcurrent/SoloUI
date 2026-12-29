using SoloUI.Input;

namespace SoloUI;

/// <summary>Text the library shows by itself, with English defaults.</summary>
/// <remarks>Replace any of these at startup, before building the interface, to translate what SoloUI shows.</remarks>
public static class Strings
{
    private static string _controlKey = "Ctrl";
    private static string _altKey = "Alt";
    private static string _shiftKey = "Shift";
    private static string _metaKey = OperatingSystem.IsWindows() ? "Win" : "Super";
    private static string?[]? _keyNames;
    private static string _ok = "OK";
    private static string _cancel = "Cancel";
    private static string _yes = "Yes";
    private static string _no = "No";

    /// <summary>Gets or sets the time picker text "Choose date".</summary>
    public static string ChooseDate { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Choose date";

    /// <summary>Gets or sets the time picker text "Choose time".</summary>
    public static string ChooseTime { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Choose time";

    /// <summary>Gets or sets the time picker text "Choose date and time".</summary>
    public static string ChooseDateTime { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Choose date and time";

    /// <summary>Gets or sets the time picker text "Edit duration".</summary>
    public static string EditDuration { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Edit duration";

    /// <summary>Gets or sets the time picker text "Choose a value".</summary>
    public static string ChooseTemporalValue { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Choose a value";

    /// <summary>Gets or sets the time picker text "Date".</summary>
    public static string Date { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Date";

    /// <summary>Gets or sets the time picker text "Hours".</summary>
    public static string Hours { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Hours";

    /// <summary>Gets or sets the time picker text "Minutes".</summary>
    public static string Minutes { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Minutes";

    /// <summary>Gets or sets the time picker text "Seconds".</summary>
    public static string Seconds { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Seconds";

    /// <summary>Gets or sets the time picker text "Days".</summary>
    public static string Days { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Days";

    /// <summary>Gets or sets the time picker text "Offset".</summary>
    public static string Offset { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Offset";

    /// <summary>Gets or sets the time picker text "Kind".</summary>
    public static string Kind { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Kind";

    /// <summary>Gets or sets the time picker text "Local".</summary>
    public static string Local { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Local";

    /// <summary>Gets or sets the time picker text "Unspecified".</summary>
    public static string Unspecified { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Unspecified";

    /// <summary>Gets or sets the time picker text "Sign".</summary>
    public static string Sign { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Sign";

    /// <summary>Gets or sets the time picker text "Positive".</summary>
    public static string Positive { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Positive";

    /// <summary>Gets or sets the time picker text "Negative".</summary>
    public static string Negative { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Negative";

    /// <summary>Gets or sets the time picker text "Apply".</summary>
    public static string Apply { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Apply";

    /// <summary>Gets or sets the time picker text "Outside the supported date or time range.".</summary>
    public static string TemporalRange { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Outside the supported date or time range.";

    /// <summary>Gets or sets the time picker text "Choose a valid date in years 1 through 9999.".</summary>
    public static string CivilDateRange { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Choose a valid date in years 1 through 9999.";

    /// <summary>Gets or sets the time picker text "This local time falls in a daylight saving gap.".</summary>
    public static string LocalTimeGap { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "This local time falls in a daylight saving gap.";

    /// <summary>Gets or sets the time picker text "UTC offset cannot exceed 14 hours.".</summary>
    public static string OffsetRange { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "UTC offset cannot exceed 14 hours.";

    /// <summary>Gets or sets the time picker text "Out of range".</summary>
    public static string TemporalPartRange { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Out of range";

    /// <summary>Gets or sets the text shown in a chart without drawable data.</summary>
    public static string ChartEmpty { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "No data";

    /// <summary>Gets or sets the fallback name of the AD era in the date picker.</summary>
    public static string DateAnnoDomini
    {
        get => field;
        set { ArgumentException.ThrowIfNullOrWhiteSpace(value); field = value; }
    } = "AD";

    /// <summary>Gets or sets the name of the BC era in the date picker.</summary>
    public static string DateBeforeChrist
    {
        get => field;
        set { ArgumentException.ThrowIfNullOrWhiteSpace(value); field = value; }
    } = "BC";

    /// <summary>Gets or sets the built-in Cut label.</summary>
    public static string Cut { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "Cut";

    /// <summary>Gets or sets the built-in Copy label.</summary>
    public static string Copy { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "Copy";

    /// <summary>Gets or sets the built-in Paste label.</summary>
    public static string Paste { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "Paste";

    /// <summary>Gets or sets the built-in Undo label.</summary>
    public static string Undo { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "Undo";

    /// <summary>Gets or sets the built-in Select All label.</summary>
    public static string SelectAll { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); } = "Select All";

    /// <summary>Gets or sets the built-in Deselect All label.</summary>
    public static string DeselectAll { get => field; set => field = value ?? throw new ArgumentNullException(nameof(value)); }
        = "Deselect All";

    /// <summary>Gets or sets the label of a dialog button that confirms. "OK" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string OK
    {
        get => _ok;
        set => _ok = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the label of a dialog button that cancels. "Cancel" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string Cancel
    {
        get => _cancel;
        set => _cancel = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the label of a dialog button that answers yes. "Yes" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string Yes
    {
        get => _yes;
        set => _yes = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the label of a dialog button that answers no. "No" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string No
    {
        get => _no;
        set => _no = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the name of the Ctrl key in shortcut text. "Ctrl" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string ControlKey
    {
        get => _controlKey;
        set => _controlKey = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the name of the Alt key in shortcut text. "Alt" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string AltKey
    {
        get => _altKey;
        set => _altKey = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the name of the Shift key in shortcut text. "Shift" by default.</summary>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string ShiftKey
    {
        get => _shiftKey;
        set => _shiftKey = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the name of the Windows or Super key in shortcut text. "Win" on Windows, "Super" elsewhere.</summary>
    /// <remarks>macOS shows modifier symbols, as its menus do, rather than names.</remarks>
    /// <exception cref="ArgumentNullException">Set to <see langword="null"/>.</exception>
    public static string MetaKey
    {
        get => _metaKey;
        set => _metaKey = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Returns the label of <paramref name="key"/> in shortcut text, such as Del, PgDn or the semicolon.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The replaced label, or the English or macOS symbol default.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is not a defined key.</exception>
    public static string GetKeyName(Key key)
    {
        ThrowIfUnknown(key);
        return _keyNames?[(int)key] ?? DefaultKeyName(key);
    }

    /// <summary>Replaces the label of <paramref name="key"/> in shortcut text.</summary>
    /// <param name="key">The key.</param>
    /// <param name="name">The label to show.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is not a defined key.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public static void SetKeyName(Key key, string name)
    {
        ThrowIfUnknown(key);
        ArgumentNullException.ThrowIfNull(name);
        (_keyNames ??= new string?[KeyCount()])[(int)key] = name;
    }

    private static void ThrowIfUnknown(Key key)
    {
        if (!Enum.IsDefined(key))
        {
            throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown key.");
        }
    }

    private static int KeyCount()
    {
        var largest = 0;
        foreach (var key in Enum.GetValues<Key>())
        {
            largest = Math.Max(largest, (int)key);
        }

        return largest + 1;
    }

    // Letters and function keys show their names; digits and punctuation their character; named keys a short label, or on
    // macOS the symbol its menus use.
    private static string DefaultKeyName(Key key)
    {
        if (OperatingSystem.IsMacOS() && MacSymbol(key) is { } symbol)
        {
            return symbol;
        }

        return key switch
        {
            >= Key.Digit0 and <= Key.Digit9 => ((char)('0' + (key - Key.Digit0))).ToString(),
            >= Key.Numpad0 and <= Key.Numpad9 => "Num " + (char)('0' + (key - Key.Numpad0)),
            Key.NumpadAdd => "Num +",
            Key.NumpadSubtract => "Num -",
            Key.NumpadMultiply => "Num *",
            Key.NumpadDivide => "Num /",
            Key.NumpadDecimal => "Num .",
            Key.NumpadEnter => "Num Enter",
            Key.Minus => "-",
            Key.Equal => "=",
            Key.LeftBracket => "[",
            Key.RightBracket => "]",
            Key.Backslash or Key.IntlBackslash => "\\",
            Key.Semicolon => ";",
            Key.Apostrophe => "'",
            Key.Grave => "`",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Slash => "/",
            Key.Escape => "Esc",
            Key.CapsLock => "Caps Lock",
            Key.LeftShift or Key.RightShift => ShiftKey,
            Key.LeftControl or Key.RightControl => ControlKey,
            Key.LeftAlt or Key.RightAlt => AltKey,
            Key.LeftMeta or Key.RightMeta => MetaKey,
            Key.ContextMenu => "Menu",
            Key.Insert => "Ins",
            Key.Delete => "Del",
            Key.PageUp => "PgUp",
            Key.PageDown => "PgDn",
            Key.PrintScreen => "PrtSc",
            Key.ScrollLock => "Scroll Lock",
            Key.NumLock => "Num Lock",
            Key.VolumeMute => "Mute",
            Key.VolumeDown => "Volume Down",
            Key.VolumeUp => "Volume Up",
            Key.MediaPlayPause => "Play/Pause",
            Key.MediaStop => "Stop",
            Key.MediaNextTrack => "Next Track",
            Key.MediaPreviousTrack => "Previous Track",
            Key.BrowserBack => "Back",
            Key.BrowserForward => "Forward",
            _ => key.ToString(),
        };
    }

    private static string? MacSymbol(Key key) => key switch
    {
        Key.Escape => "⎋",
        Key.Tab => "⇥",
        Key.CapsLock => "⇪",
        Key.Enter => "↩",
        Key.Backspace => "⌫",
        Key.Delete => "⌦",
        Key.Home => "↖",
        Key.End => "↘",
        Key.PageUp => "⇞",
        Key.PageDown => "⇟",
        Key.Left => "←",
        Key.Up => "↑",
        Key.Right => "→",
        Key.Down => "↓",
        _ => null,
    };
}
