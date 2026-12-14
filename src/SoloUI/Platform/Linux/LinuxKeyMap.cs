using System.Text;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

// Linux evdev positions on the US keyboard. Wayland supplies these raw codes;
// adding eight belongs only at the XKB lookup, never at this physical map.
internal static class LinuxKeyMap
{
    private static readonly Key[] _physical =
    [
        Key.None, Key.Escape, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8,
        Key.Digit9, Key.Digit0, Key.Minus, Key.Equal, Key.Backspace, Key.Tab, Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y,
        Key.U, Key.I, Key.O, Key.P, Key.LeftBracket, Key.RightBracket, Key.Enter, Key.LeftControl, Key.A, Key.S, Key.D,
        Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon, Key.Apostrophe, Key.Grave, Key.LeftShift, Key.Backslash,
        Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma, Key.Period, Key.Slash, Key.RightShift,
        Key.NumpadMultiply, Key.LeftAlt, Key.Space, Key.CapsLock, Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7,
        Key.F8, Key.F9, Key.F10, Key.NumLock, Key.ScrollLock, Key.Numpad7, Key.Numpad8, Key.Numpad9, Key.NumpadSubtract,
        Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.NumpadAdd, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad0,
        Key.NumpadDecimal, Key.None, Key.None, Key.IntlBackslash, Key.F11, Key.F12, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.NumpadEnter, Key.RightControl, Key.NumpadDivide, Key.PrintScreen, Key.RightAlt,
        Key.None, Key.Home, Key.Up, Key.PageUp, Key.Left, Key.Right, Key.End, Key.Down, Key.PageDown, Key.Insert, Key.Delete,
        Key.None, Key.VolumeMute, Key.VolumeDown, Key.VolumeUp, Key.None, Key.None, Key.None, Key.Pause, Key.None,
        Key.NumpadDecimal, Key.None, Key.None, Key.None, Key.LeftMeta, Key.RightMeta, Key.ContextMenu, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.ContextMenu, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.BrowserBack, Key.BrowserForward, Key.None, Key.None,
        Key.None, Key.MediaNextTrack, Key.MediaPlayPause, Key.MediaPreviousTrack, Key.MediaStop, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.F13, Key.F14, Key.F15, Key.F16, Key.F17, Key.F18, Key.F19, Key.F20, Key.F21,
        Key.F22, Key.F23, Key.F24, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
        Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None, Key.None,
    ];

    internal static Key Physical(uint code) => code < _physical.Length ? _physical[code] : Key.None;

    internal static Key Logical(uint symbol, uint unshiftedSymbol, uint character, uint code)
    {
        Key named = LinuxKeySymbols.Named(symbol);
        if (named != Key.None)
        {
            return named;
        }

        if (unshiftedSymbol is >= 'a' and <= 'z')
        {
            return Key.A + (int)(unshiftedSymbol - 'a');
        }

        if (unshiftedSymbol is >= 'A' and <= 'Z')
        {
            return Key.A + (int)(unshiftedSymbol - 'A');
        }

        Key physical = Physical(code);
        if (unshiftedSymbol == 0)
        {
            return Key.None;
        }

        if (physical is >= Key.Digit0 and <= Key.Digit9)
        {
            return physical;
        }

        Key printable = LinuxKeySymbols.Printable(unshiftedSymbol);
        if (printable != Key.None)
        {
            return printable;
        }

        // The enum has no member for many scripts and punctuation symbols.
        // Retain their positional shortcut fallback, never discard named remaps.
        return character <= 0x10ffff && Rune.TryCreate((int)character, out Rune rune) && !Rune.IsControl(rune) ? physical : Key.None;
    }
}
