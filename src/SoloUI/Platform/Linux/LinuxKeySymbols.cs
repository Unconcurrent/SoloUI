using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal static class LinuxKeySymbols
{
    private static readonly Dictionary<uint, Key> _named = new()
    {
        [0xff08] = Key.Backspace,
        [0xff09] = Key.Tab,
        [0xfe20] = Key.Tab,
        [0xff0d] = Key.Enter,
        [0xff13] = Key.Pause,
        [0xff14] = Key.ScrollLock,
        [0xff15] = Key.PrintScreen,
        [0xff1b] = Key.Escape,
        [0xff50] = Key.Home,
        [0xff51] = Key.Left,
        [0xff52] = Key.Up,
        [0xff53] = Key.Right,
        [0xff54] = Key.Down,
        [0xff55] = Key.PageUp,
        [0xff56] = Key.PageDown,
        [0xff57] = Key.End,
        [0xff61] = Key.PrintScreen,
        [0xff63] = Key.Insert,
        [0xff67] = Key.ContextMenu,
        [0xff6b] = Key.Pause,
        [0xff7e] = Key.RightAlt,
        [0xff7f] = Key.NumLock,
        [0xff80] = Key.Space,
        [0xff89] = Key.Tab,
        [0xff8d] = Key.NumpadEnter,
        [0xff95] = Key.Home,
        [0xff96] = Key.Left,
        [0xff97] = Key.Up,
        [0xff98] = Key.Right,
        [0xff99] = Key.Down,
        [0xff9a] = Key.PageUp,
        [0xff9b] = Key.PageDown,
        [0xff9c] = Key.End,
        [0xff9e] = Key.Insert,
        [0xff9f] = Key.Delete,
        [0xffaa] = Key.NumpadMultiply,
        [0xffab] = Key.NumpadAdd,
        [0xffac] = Key.NumpadDecimal,
        [0xffad] = Key.NumpadSubtract,
        [0xffae] = Key.NumpadDecimal,
        [0xffaf] = Key.NumpadDivide,
        [0xffbd] = Key.Equal,
        [0xffe1] = Key.LeftShift,
        [0xffe2] = Key.RightShift,
        [0xffe3] = Key.LeftControl,
        [0xffe4] = Key.RightControl,
        [0xffe5] = Key.CapsLock,
        [0xffe6] = Key.CapsLock,
        [0xffe7] = Key.LeftMeta,
        [0xffe8] = Key.RightMeta,
        [0xffe9] = Key.LeftAlt,
        [0xffea] = Key.RightAlt,
        [0xffeb] = Key.LeftMeta,
        [0xffec] = Key.RightMeta,
        [0xffed] = Key.LeftMeta,
        [0xffee] = Key.RightMeta,
        [0xffff] = Key.Delete,
        [0xfe03] = Key.RightAlt,
        [0x1008ff11] = Key.VolumeDown,
        [0x1008ff12] = Key.VolumeMute,
        [0x1008ff13] = Key.VolumeUp,
        [0x1008ff14] = Key.MediaPlayPause,
        [0x1008ff15] = Key.MediaStop,
        [0x1008ff16] = Key.MediaPreviousTrack,
        [0x1008ff17] = Key.MediaNextTrack,
        [0x1008ff26] = Key.BrowserBack,
        [0x1008ff27] = Key.BrowserForward,
        [0x1008ff31] = Key.MediaPlayPause,
    };

    internal static Key Named(uint symbol)
    {
        if (symbol is >= 0xffbe and <= 0xffd5)
        {
            return Key.F1 + (int)(symbol - 0xffbe);
        }

        if (symbol is >= 0xffb0 and <= 0xffb9)
        {
            return Key.Numpad0 + (int)(symbol - 0xffb0);
        }

        return symbol is >= 0xff91 and <= 0xff94 ? Key.F1 + (int)(symbol - 0xff91) : _named.GetValueOrDefault(symbol);
    }

    internal static Key Printable(uint symbol)
    {
        if (symbol is >= '0' and <= '9')
        {
            return Key.Digit0 + (int)(symbol - '0');
        }

        return symbol switch
        {
            ' ' => Key.Space,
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
}
