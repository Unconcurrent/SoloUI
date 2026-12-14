using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal static class WindowsKeys
{
    internal static KeyTextStroke TextStroke(uint key)
    {
        uint value = Win32.MapVirtualKeyEx(key, 2, Win32.GetKeyboardLayout(0)) & 0xffff;
        var locks = ((Win32.GetKeyState(0x14) & 1) != 0 ? KeyboardLocks.Caps : KeyboardLocks.None) |
            ((Win32.GetKeyState(0x90) & 1) != 0 ? KeyboardLocks.Num : KeyboardLocks.None);
        return new(char.ToLowerInvariant((char)value), 0, locks);
    }

    internal static Key Logical(uint vk, uint bits)
    {
        var extended = (bits & 0x01000000) != 0;
        var scan = (bits >> 16) & 255;
        if (vk is >= 'A' and <= 'Z')
        {
            return Key.A + (int)(vk - 'A');
        }

        if (vk is >= '0' and <= '9')
        {
            return Key.Digit0 + (int)(vk - '0');
        }

        if (vk is >= 0x70 and <= 0x87)
        {
            return Key.F1 + (int)(vk - 0x70);
        }

        if (vk is >= 0x60 and <= 0x69)
        {
            return Key.Numpad0 + (int)(vk - 0x60);
        }

        return vk switch
        {
            0x10 => scan == 0x36 ? Key.RightShift : Key.LeftShift,
            0x11 => extended ? Key.RightControl : Key.LeftControl,
            0x12 => extended ? Key.RightAlt : Key.LeftAlt,
            0x0d => extended ? Key.NumpadEnter : Key.Enter,
            0x08 => Key.Backspace,
            0x09 => Key.Tab,
            0x13 => Key.Pause,
            0x14 => Key.CapsLock,
            0x1b => Key.Escape,
            0x20 => Key.Space,
            0x21 => Key.PageUp,
            0x22 => Key.PageDown,
            0x23 => Key.End,
            0x24 => Key.Home,
            0x25 => Key.Left,
            0x26 => Key.Up,
            0x27 => Key.Right,
            0x28 => Key.Down,
            0x2c => Key.PrintScreen,
            0x2d => Key.Insert,
            0x2e => Key.Delete,
            0x5b => Key.LeftMeta,
            0x5c => Key.RightMeta,
            0x5d => Key.ContextMenu,
            0x6a => Key.NumpadMultiply,
            0x6b => Key.NumpadAdd,
            0x6d => Key.NumpadSubtract,
            0x6e => Key.NumpadDecimal,
            0x6f => Key.NumpadDivide,
            0x90 => Key.NumLock,
            0x91 => Key.ScrollLock,
            0xa6 => Key.BrowserBack,
            0xa7 => Key.BrowserForward,
            0xad => Key.VolumeMute,
            0xae => Key.VolumeDown,
            0xaf => Key.VolumeUp,
            0xb0 => Key.MediaNextTrack,
            0xb1 => Key.MediaPreviousTrack,
            0xb2 => Key.MediaStop,
            0xb3 => Key.MediaPlayPause,
            _ => Punctuation(vk),
        };
    }

    private static Key Punctuation(uint vk)
    {
        var symbol = (char)Win32.MapVirtualKeyEx(vk, 2, Win32.GetKeyboardLayout(0));
        return symbol switch
        {
            '-' => Key.Minus,
            '=' => Key.Equal,
            '[' => Key.LeftBracket,
            ']' => Key.RightBracket,
            '\\' => Key.Backslash,
            ';' => Key.Semicolon,
            '\'' => Key.Apostrophe,
            '`' => Key.Grave,
            ',' => Key.Comma,
            '.' => Key.Period,
            '/' => Key.Slash,
            _ => Key.None,
        };
    }

    internal static Key Physical(uint bits)
    {
        var scan = (bits >> 16) & 255;
        if ((bits & 0x01000000) != 0)
        {
            return Extended(scan);
        }

        if (scan is >= 2 and <= 11)
        {
            return Key.Digit0 + (int)((scan - 1) % 10);
        }

        if (scan is >= 16 and <= 25)
        {
            return Key.A + ("QWERTYUIOP"[(int)scan - 16] - 'A');
        }

        if (scan is >= 30 and <= 38)
        {
            return Key.A + ("ASDFGHJKL"[(int)scan - 30] - 'A');
        }

        if (scan is >= 44 and <= 50)
        {
            return Key.A + ("ZXCVBNM"[(int)scan - 44] - 'A');
        }

        return Standard(scan);
    }

    private static Key Standard(uint scan) => scan switch
    {
        >= 0x3b and <= 0x44 => Key.F1 + ((int)scan - 0x3b),
        0x57 => Key.F11,
        0x58 => Key.F12,
        1 => Key.Escape,
        0x0c => Key.Minus,
        0x0d => Key.Equal,
        0x0e => Key.Backspace,
        0x0f => Key.Tab,
        0x1a => Key.LeftBracket,
        0x1b => Key.RightBracket,
        0x1c => Key.Enter,
        0x1d => Key.LeftControl,
        0x27 => Key.Semicolon,
        0x28 => Key.Apostrophe,
        0x29 => Key.Grave,
        0x2a => Key.LeftShift,
        0x2b => Key.Backslash,
        0x33 => Key.Comma,
        0x34 => Key.Period,
        0x35 => Key.Slash,
        0x36 => Key.RightShift,
        0x37 => Key.NumpadMultiply,
        0x38 => Key.LeftAlt,
        0x39 => Key.Space,
        0x3a => Key.CapsLock,
        0x45 => Key.NumLock,
        0x46 => Key.ScrollLock,
        0x47 => Key.Numpad7,
        0x48 => Key.Numpad8,
        0x49 => Key.Numpad9,
        0x4a => Key.NumpadSubtract,
        0x4b => Key.Numpad4,
        0x4c => Key.Numpad5,
        0x4d => Key.Numpad6,
        0x4e => Key.NumpadAdd,
        0x4f => Key.Numpad1,
        0x50 => Key.Numpad2,
        0x51 => Key.Numpad3,
        0x52 => Key.Numpad0,
        0x53 => Key.NumpadDecimal,
        0x56 => Key.IntlBackslash,
        _ => Key.None,
    };

    private static Key Extended(uint scan) => scan switch
    {
        0x1c => Key.NumpadEnter,
        0x1d => Key.RightControl,
        0x35 => Key.NumpadDivide,
        0x37 => Key.PrintScreen,
        0x38 => Key.RightAlt,
        0x47 => Key.Home,
        0x48 => Key.Up,
        0x49 => Key.PageUp,
        0x4b => Key.Left,
        0x4d => Key.Right,
        0x4f => Key.End,
        0x50 => Key.Down,
        0x51 => Key.PageDown,
        0x52 => Key.Insert,
        0x53 => Key.Delete,
        0x5b => Key.LeftMeta,
        0x5c => Key.RightMeta,
        0x5d => Key.ContextMenu,
        _ => Key.None,
    };

    internal static KeyModifiers Modifiers() =>
        (Pressed(0x10) ? KeyModifiers.Shift : 0) | (Pressed(0x11) ? KeyModifiers.Control : 0) |
        (Pressed(0x12) ? KeyModifiers.Alt : 0) | (Pressed(0x5b) || Pressed(0x5c) ? KeyModifiers.Meta : 0);

    internal static KeyModifiers ModifiersBefore(Key key, bool down)
    {
        var current = Modifiers();
        var (modifier, other) = key switch
        {
            Key.LeftShift => (KeyModifiers.Shift, 0xa1),
            Key.RightShift => (KeyModifiers.Shift, 0xa0),
            Key.LeftControl => (KeyModifiers.Control, 0xa3),
            Key.RightControl => (KeyModifiers.Control, 0xa2),
            Key.LeftAlt => (KeyModifiers.Alt, 0xa5),
            Key.RightAlt => (KeyModifiers.Alt, 0xa4),
            Key.LeftMeta => (KeyModifiers.Meta, 0x5c),
            Key.RightMeta => (KeyModifiers.Meta, 0x5b),
            _ => (KeyModifiers.None, 0),
        };
        return !down || Pressed(other) ? current | modifier : current & ~modifier;
    }

    private static bool Pressed(int key) => Win32.GetKeyState(key) < 0;
}
