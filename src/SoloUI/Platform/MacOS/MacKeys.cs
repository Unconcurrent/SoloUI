using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static class MacKeys
{
    // AppKit keyCode is the virtual key on an ANSI keyboard. The active text layout is queried separately.
    private static readonly Key[] _ansi =
    [
        Key.A, Key.S, Key.D, Key.F, Key.H, Key.G, Key.Z, Key.X, Key.C, Key.V, Key.IntlBackslash, Key.B,
        Key.Q, Key.W, Key.E, Key.R, Key.Y, Key.T, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit6, Key.Digit5,
        Key.Equal, Key.Digit9, Key.Digit7, Key.Minus, Key.Digit8, Key.Digit0, Key.RightBracket, Key.O,
        Key.U, Key.LeftBracket, Key.I, Key.P, Key.Enter, Key.L, Key.J, Key.Apostrophe, Key.K, Key.Semicolon,
        Key.Backslash, Key.Comma, Key.Slash, Key.N, Key.M, Key.Period, Key.Tab, Key.Space, Key.Grave,
        Key.Backspace, Key.None, Key.Escape, Key.RightMeta, Key.LeftMeta, Key.LeftShift, Key.CapsLock, Key.LeftAlt,
        Key.LeftControl, Key.RightShift, Key.RightAlt, Key.RightControl,
    ];

    internal static KeyModifiers Modifiers(nuint flags) =>
        (((flags >> 17) & 1) != 0 ? KeyModifiers.Shift : KeyModifiers.None)
        | (((flags >> 18) & 1) != 0 ? KeyModifiers.Control : KeyModifiers.None)
        | (((flags >> 19) & 1) != 0 ? KeyModifiers.Alt : KeyModifiers.None)
        | (((flags >> 20) & 1) != 0 ? KeyModifiers.Meta : KeyModifiers.None);

    internal static bool? ModifierDown(Key key, nuint flags)
    {
        // These are the per-side modifier bits used in the Quartz event flags.
        nuint mask = key switch
        {
            Key.LeftShift => 0x2,
            Key.RightShift => 0x4,
            Key.LeftControl => 0x1,
            Key.RightControl => 0x2000,
            Key.LeftAlt => 0x20,
            Key.RightAlt => 0x40,
            Key.LeftMeta => 0x8,
            Key.RightMeta => 0x10,
            Key.CapsLock => 1u << 16,
            _ => 0,
        };
        return mask == 0 ? null : (flags & mask) != 0;
    }

    internal static Key Physical(ushort code) => code < _ansi.Length ? _ansi[code] : Extended(code);

    private static Key Extended(ushort code) => code switch
    {
        64 => Key.F17,
        65 => Key.NumpadDecimal,
        67 => Key.NumpadMultiply,
        69 => Key.NumpadAdd,
        71 => Key.NumLock,
        75 => Key.NumpadDivide,
        76 => Key.NumpadEnter,
        78 => Key.NumpadSubtract,
        79 => Key.F18,
        80 => Key.F19,
        82 => Key.Numpad0,
        83 => Key.Numpad1,
        84 => Key.Numpad2,
        85 => Key.Numpad3,
        86 => Key.Numpad4,
        87 => Key.Numpad5,
        88 => Key.Numpad6,
        89 => Key.Numpad7,
        90 => Key.F20,
        91 => Key.Numpad8,
        92 => Key.Numpad9,
        96 => Key.F5,
        97 => Key.F6,
        98 => Key.F7,
        99 => Key.F3,
        100 => Key.F8,
        101 => Key.F9,
        103 => Key.F11,
        105 => Key.F13,
        106 => Key.F16,
        107 => Key.F14,
        109 => Key.F10,
        111 => Key.F12,
        113 => Key.F15,
        114 => Key.Insert,
        115 => Key.Home,
        116 => Key.PageUp,
        117 => Key.Delete,
        118 => Key.F4,
        119 => Key.End,
        120 => Key.F2,
        121 => Key.PageDown,
        122 => Key.F1,
        123 => Key.Left,
        124 => Key.Right,
        125 => Key.Down,
        126 => Key.Up,
        _ => Key.None,
    };

    internal static KeyTextStroke TextStroke(nint unmodified, nint nativeEvent, nuint flags, KeyModifiers modifiers)
    {
        var code = PrintableScalar(unmodified);
        int shifted = modifiers.HasFlag(KeyModifiers.Shift) && nativeEvent != 0
            ? PrintableScalar(Get(nativeEvent, Selector("charactersByApplyingModifiers:"), (nuint)1 << 17)) : 0;
        return new(code, shifted, (flags & (1u << 16)) != 0 ? KeyboardLocks.Caps : KeyboardLocks.None);
    }

    private static int PrintableScalar(nint characters)
    {
        int length = (int)Get(characters, Selector("length"));
        if (length == 0) { return 0; }
        var first = (char)Get(characters, Selector("characterAtIndex:"), (nuint)0);
        if (length >= 2 && char.IsHighSurrogate(first) &&
            System.Text.Rune.TryCreate(first, (char)Get(characters, Selector("characterAtIndex:"), (nuint)1), out var rune))
        {
            return rune.Value;
        }
        return char.IsControl(first) || char.IsSurrogate(first) || first is >= '\uf700' and <= '\uf8ff' ? 0 : first;
    }

    internal static Key Logical(nint characters, Key physical)
    {
        if (physical is >= Key.Digit0 and <= Key.Digit9 or >= Key.Numpad0 and <= Key.NumpadEnter
            || Get(characters, Selector("length")) == 0) { return physical; }
        var symbol = char.ToUpperInvariant((char)Get(characters, Selector("characterAtIndex:"), (nuint)0));
        return symbol switch
        {
            >= 'A' and <= 'Z' => Key.A + (symbol - 'A'),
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
            _ => physical,
        };
    }
}
