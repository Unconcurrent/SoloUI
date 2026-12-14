namespace SoloUI.Input;

/// <summary>
/// Identifies a keyboard key independently of the text it produces.
/// </summary>
/// <remarks>
/// <para>
/// In a key event, <c>Key</c> names the key, never the character it produces. For printable keys Shift and other levels
/// never change it: US Shift+7 is <see cref="Digit7"/> with Shift. Named keys that type nothing, keypad keys by NumLock and keys the user
/// remapped come from the system's resulting key, so CapsLock remapped to Escape arrives as <see cref="Escape"/>, and
/// keypad 7 is <see cref="Home"/> with NumLock off and <see cref="Numpad7"/> with it on. Letters follow the active
/// layout, so the key labelled A on an AZERTY keyboard is <see cref="A"/>; a layout with no Latin letters, such as
/// Cyrillic, reports the letter at that position on a US keyboard, so Ctrl+S works on every layout. The main row digit
/// keys are digits by position, as Windows virtual keys treat them, so French Ctrl+1 is Ctrl+<see cref="Digit1"/> although
/// that key types an ampersand. Other punctuation is the active layout's unshifted symbol when this enum has a member for
/// it, otherwise the key at that position on a US keyboard.
/// </para>
/// <para>
/// <c>PhysicalKey</c> is the key's position, the key at that place on a US keyboard, independent of layout, lock state
/// and remapping.
/// </para>
/// <para>Text typed by the user arrives separately as text input, never derived from these values.</para>
/// </remarks>
public enum Key
{
    /// <summary>No key, or a key SoloUI does not identify.</summary>
    None,

    /// <summary>The A key.</summary>
    A,

    /// <summary>The B key.</summary>
    B,

    /// <summary>The C key.</summary>
    C,

    /// <summary>The D key.</summary>
    D,

    /// <summary>The E key.</summary>
    E,

    /// <summary>The F key.</summary>
    F,

    /// <summary>The G key.</summary>
    G,

    /// <summary>The H key.</summary>
    H,

    /// <summary>The I key.</summary>
    I,

    /// <summary>The J key.</summary>
    J,

    /// <summary>The K key.</summary>
    K,

    /// <summary>The L key.</summary>
    L,

    /// <summary>The M key.</summary>
    M,

    /// <summary>The N key.</summary>
    N,

    /// <summary>The O key.</summary>
    O,

    /// <summary>The P key.</summary>
    P,

    /// <summary>The Q key.</summary>
    Q,

    /// <summary>The R key.</summary>
    R,

    /// <summary>The S key.</summary>
    S,

    /// <summary>The T key.</summary>
    T,

    /// <summary>The U key.</summary>
    U,

    /// <summary>The V key.</summary>
    V,

    /// <summary>The W key.</summary>
    W,

    /// <summary>The X key.</summary>
    X,

    /// <summary>The Y key.</summary>
    Y,

    /// <summary>The Z key.</summary>
    Z,

    /// <summary>The 0 key on the main keyboard row.</summary>
    Digit0,

    /// <summary>The 1 key on the main keyboard row.</summary>
    Digit1,

    /// <summary>The 2 key on the main keyboard row.</summary>
    Digit2,

    /// <summary>The 3 key on the main keyboard row.</summary>
    Digit3,

    /// <summary>The 4 key on the main keyboard row.</summary>
    Digit4,

    /// <summary>The 5 key on the main keyboard row.</summary>
    Digit5,

    /// <summary>The 6 key on the main keyboard row.</summary>
    Digit6,

    /// <summary>The 7 key on the main keyboard row.</summary>
    Digit7,

    /// <summary>The 8 key on the main keyboard row.</summary>
    Digit8,

    /// <summary>The 9 key on the main keyboard row.</summary>
    Digit9,

    /// <summary>The F1 function key.</summary>
    F1,

    /// <summary>The F2 function key.</summary>
    F2,

    /// <summary>The F3 function key.</summary>
    F3,

    /// <summary>The F4 function key.</summary>
    F4,

    /// <summary>The F5 function key.</summary>
    F5,

    /// <summary>The F6 function key.</summary>
    F6,

    /// <summary>The F7 function key.</summary>
    F7,

    /// <summary>The F8 function key.</summary>
    F8,

    /// <summary>The F9 function key.</summary>
    F9,

    /// <summary>The F10 function key.</summary>
    F10,

    /// <summary>The F11 function key.</summary>
    F11,

    /// <summary>The F12 function key.</summary>
    F12,

    /// <summary>The F13 function key.</summary>
    F13,

    /// <summary>The F14 function key.</summary>
    F14,

    /// <summary>The F15 function key.</summary>
    F15,

    /// <summary>The F16 function key.</summary>
    F16,

    /// <summary>The F17 function key.</summary>
    F17,

    /// <summary>The F18 function key.</summary>
    F18,

    /// <summary>The F19 function key.</summary>
    F19,

    /// <summary>The F20 function key.</summary>
    F20,

    /// <summary>The F21 function key.</summary>
    F21,

    /// <summary>The F22 function key.</summary>
    F22,

    /// <summary>The F23 function key.</summary>
    F23,

    /// <summary>The F24 function key.</summary>
    F24,

    /// <summary>The Escape key.</summary>
    Escape,

    /// <summary>The Tab key.</summary>
    Tab,

    /// <summary>The Caps Lock key.</summary>
    CapsLock,

    /// <summary>The left Shift key.</summary>
    LeftShift,

    /// <summary>The right Shift key.</summary>
    RightShift,

    /// <summary>The left Control key.</summary>
    LeftControl,

    /// <summary>The right Control key.</summary>
    RightControl,

    /// <summary>The left Alt key, Option on macOS.</summary>
    LeftAlt,

    /// <summary>The right Alt key, Option on macOS; AltGr on many layouts.</summary>
    RightAlt,

    /// <summary>The left Windows, Command or Super key.</summary>
    LeftMeta,

    /// <summary>The right Windows, Command or Super key.</summary>
    RightMeta,

    /// <summary>The Menu key, which opens a context menu.</summary>
    ContextMenu,

    /// <summary>The space bar.</summary>
    Space,

    /// <summary>The Enter key on the main keyboard.</summary>
    Enter,

    /// <summary>The Backspace key.</summary>
    Backspace,

    /// <summary>The Insert key.</summary>
    Insert,

    /// <summary>The Delete key.</summary>
    Delete,

    /// <summary>The Home key.</summary>
    Home,

    /// <summary>The End key.</summary>
    End,

    /// <summary>The Page Up key.</summary>
    PageUp,

    /// <summary>The Page Down key.</summary>
    PageDown,

    /// <summary>The Left arrow key.</summary>
    Left,

    /// <summary>The Up arrow key.</summary>
    Up,

    /// <summary>The Right arrow key.</summary>
    Right,

    /// <summary>The Down arrow key.</summary>
    Down,

    /// <summary>The Print Screen key.</summary>
    PrintScreen,

    /// <summary>The Scroll Lock key.</summary>
    ScrollLock,

    /// <summary>The Pause key.</summary>
    Pause,

    /// <summary>The Num Lock key.</summary>
    NumLock,

    /// <summary>The 0 key on the numeric keypad.</summary>
    Numpad0,

    /// <summary>The 1 key on the numeric keypad.</summary>
    Numpad1,

    /// <summary>The 2 key on the numeric keypad.</summary>
    Numpad2,

    /// <summary>The 3 key on the numeric keypad.</summary>
    Numpad3,

    /// <summary>The 4 key on the numeric keypad.</summary>
    Numpad4,

    /// <summary>The 5 key on the numeric keypad.</summary>
    Numpad5,

    /// <summary>The 6 key on the numeric keypad.</summary>
    Numpad6,

    /// <summary>The 7 key on the numeric keypad.</summary>
    Numpad7,

    /// <summary>The 8 key on the numeric keypad.</summary>
    Numpad8,

    /// <summary>The 9 key on the numeric keypad.</summary>
    Numpad9,

    /// <summary>The + key on the numeric keypad.</summary>
    NumpadAdd,

    /// <summary>The - key on the numeric keypad.</summary>
    NumpadSubtract,

    /// <summary>The * key on the numeric keypad.</summary>
    NumpadMultiply,

    /// <summary>The / key on the numeric keypad.</summary>
    NumpadDivide,

    /// <summary>The decimal separator key on the numeric keypad.</summary>
    NumpadDecimal,

    /// <summary>The Enter key on the numeric keypad.</summary>
    NumpadEnter,

    /// <summary>The - and _ key on a US keyboard.</summary>
    Minus,

    /// <summary>The = and + key on a US keyboard.</summary>
    Equal,

    /// <summary>The [ and { key on a US keyboard.</summary>
    LeftBracket,

    /// <summary>The ] and } key on a US keyboard.</summary>
    RightBracket,

    /// <summary>The \ and | key on a US keyboard.</summary>
    Backslash,

    /// <summary>The ; and : key on a US keyboard.</summary>
    Semicolon,

    /// <summary>The ' and " key on a US keyboard.</summary>
    Apostrophe,

    /// <summary>The ` and ~ key on a US keyboard.</summary>
    Grave,

    /// <summary>The , and &lt; key on a US keyboard.</summary>
    Comma,

    /// <summary>The . and &gt; key on a US keyboard.</summary>
    Period,

    /// <summary>The / and ? key on a US keyboard.</summary>
    Slash,

    /// <summary>The extra key beside the left Shift key on ISO keyboards.</summary>
    IntlBackslash,

    /// <summary>The volume mute media key.</summary>
    VolumeMute,

    /// <summary>The volume down media key.</summary>
    VolumeDown,

    /// <summary>The volume up media key.</summary>
    VolumeUp,

    /// <summary>The play or pause media key.</summary>
    MediaPlayPause,

    /// <summary>The stop media key.</summary>
    MediaStop,

    /// <summary>The next track media key.</summary>
    MediaNextTrack,

    /// <summary>The previous track media key.</summary>
    MediaPreviousTrack,

    /// <summary>The browser Back key, also sent by some mouse side buttons as a key.</summary>
    BrowserBack,

    /// <summary>The browser Forward key.</summary>
    BrowserForward,
}
