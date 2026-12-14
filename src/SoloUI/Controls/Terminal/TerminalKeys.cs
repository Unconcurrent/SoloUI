using System.Globalization;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

internal static class TerminalKeys
{
    internal static string? Encode(Key key, KeyModifiers held, TerminalParser parser, bool repeated = false, bool released = false,
        Key physical = Key.None, string? text = null, KeyTextStroke stroke = default)
    {
        int modifier = 1 + (int)(held & KeyModifiers.Shift)
            + (held.HasFlag(KeyModifiers.Alt) ? 2 : 0)
            + (held.HasFlag(KeyModifiers.Control) ? 4 : 0)
            + (held.HasFlag(KeyModifiers.Meta) ? 8 : 0);
        if (Kitty(key, physical, modifier, parser.KeyboardFlags, repeated, released, text, stroke) is { } kitty) { return kitty; }
        if (released) { return null; }

        var data = Legacy(key, held, modifier, parser.ApplicationCursor);
        return data is not null && held.HasFlag(KeyModifiers.Alt) && TextKey(key) != 0 ? "\u001b" + data : data;
    }

    private static string? Legacy(Key key, KeyModifiers held, int modifier, bool application)
    {
        if (held.HasFlag(KeyModifiers.Control) && TextKey(key) is var control && control != 0)
        {
            return ControlAscii(control).ToString();
        }
        if (held.HasFlag(KeyModifiers.Alt) && TextKey(key) is var alt && alt != 0)
        {
            return (held.HasFlag(KeyModifiers.Shift) ? Shifted(alt) : alt).ToString();
        }

        char final = CursorFinal(key);
        if (final != '\0')
        {
            if (modifier == 1) { return (application ? "\u001bO" : "\u001b[") + final; }
            return string.Create(CultureInfo.InvariantCulture, $"\u001b[1;{modifier}{final}");
        }
        return LegacyOther(key, held, modifier);
    }

    private static char CursorFinal(Key key) => key switch
    {
        Key.Up => 'A',
        Key.Down => 'B',
        Key.Right => 'C',
        Key.Left => 'D',
        Key.Home => 'H',
        Key.End => 'F',
        _ => '\0',
    };

    private static string? LegacyOther(Key key, KeyModifiers held, int modifier)
    {
        if (key is >= Key.F1 and <= Key.F4)
        {
            char code = (char)('P' + key - Key.F1);
            return modifier == 1 ? "\u001bO" + code : string.Create(CultureInfo.InvariantCulture, $"\u001b[1;{modifier}{code}");
        }
        int number = TildeCode(key);
        if (number != 0)
        {
            return modifier == 1 ? string.Create(CultureInfo.InvariantCulture, $"\u001b[{number}~") :
                string.Create(CultureInfo.InvariantCulture, $"\u001b[{number};{modifier}~");
        }
        return LegacyControlKey(key, held);
    }

    private static string? LegacyControlKey(Key key, KeyModifiers modifiers)
    {
        bool alt = modifiers.HasFlag(KeyModifiers.Alt);
        bool control = modifiers.HasFlag(KeyModifiers.Control);
        string? data = key switch
        {
            Key.Enter or Key.NumpadEnter => "\r",
            Key.Tab when modifiers.HasFlag(KeyModifiers.Shift) && !(control && alt) => "\u001b[Z",
            Key.Tab => "\t",
            Key.Backspace => control ? "\b" : "\u007f",
            Key.Escape => "\u001b",
            _ => null,
        };
        return alt && data is not null ? "\u001b" + data : data;
    }

    private static int TildeCode(Key key) => key switch
    {
        Key.Insert => 2,
        Key.Delete => 3,
        Key.PageUp => 5,
        Key.PageDown => 6,
        Key.F5 => 15,
        Key.F6 => 17,
        Key.F7 => 18,
        Key.F8 => 19,
        Key.F9 => 20,
        Key.F10 => 21,
        Key.F11 => 23,
        Key.F12 => 24,
        _ => 0,
    };

    internal static bool WaitsForText(Key key, KeyModifiers modifiers, int flags, KeyTextStroke stroke) =>
        (flags & 24) == 24 && (TextCode(key, stroke) != 0 || IsTextKeypad(key)) && (modifiers & ~KeyModifiers.Shift) == 0;

    internal static string? EncodeCommitted(string text, int flags) => (flags & 8) == 0 ? text :
        (flags & 16) == 0 ? null : EncodeUnicode(0, Key.None, '\0', 1, flags, 1, text);

    private static string? Kitty(Key key, Key physical, int modifier, int flags, bool repeated, bool released, string? text,
        KeyTextStroke stroke)
    {
        if (flags == 0 || released && (flags & 2) == 0) { return null; }
        int eventType = (flags & 2) == 0 ? 1 : released ? 3 : repeated ? 2 : 1;
        bool allKeys = (flags & 8) != 0;
        if (!allKeys && key is Key.Enter or Key.Tab or Key.Backspace) { return null; }
        if (allKeys || (flags & 1) != 0 && TextCode(key, stroke) == 0)
        {
            modifier += LockBits(stroke.Locks);
        }
        if ((allKeys || (flags & 1) != 0) && KeypadCode(key, physical, allKeys) is > 0 and var keypad)
        {
            return EncodeUnicode(keypad, Key.None, 0, modifier, flags, eventType, text);
        }
        if (KittyFunction(key) is { } function)
        {
            if (modifier == 1 && eventType == 1 && function.Code == 1) { return "\u001b[" + function.Ending; }
            return EncodeCsi(function.Code, function.Ending, modifier, eventType);
        }
        int plain = TextCode(key, stroke);
        if (plain != 0 && !allKeys && (modifier <= 2 || (flags & 1) == 0)) { return null; }
        int code = plain != 0 ? plain : UnicodeCode(key, allKeys);
        if (code == 0) { return null; }
        return EncodeUnicode(code, physical, plain, modifier, flags, eventType, text, stroke.Shifted);
    }

    private static string EncodeUnicode(int code, Key physical, int plain, int modifier, int flags,
        int eventType, string? text, int shiftedCode = 0)
    {
        if ((flags & 4) == 0 && (flags & 24) != 24) { return EncodeCsi(code, 'u', modifier, eventType); }
        var value = new StringBuilder("\u001b[");
        _ = value.Append(code);
        if ((flags & 4) != 0 && plain != 0)
        {
            AppendAlternates(value, physical, plain, (modifier & 1) == 0, shiftedCode, text);
        }
        _ = value.Append(';').Append(modifier);
        if (eventType != 1) { _ = value.Append(':').Append(eventType); }
        if ((flags & 24) == 24 && eventType != 3 && !string.IsNullOrEmpty(text))
        {
            char delimiter = ';';
            foreach (var rune in text.EnumerateRunes())
            {
                if (Rune.IsControl(rune)) { continue; }
                _ = value.Append(delimiter).Append(rune.Value);
                delimiter = ':';
            }
        }
        return value.Append('u').ToString();
    }

    private static void AppendAlternates(StringBuilder value, Key physical, int plain, bool shifted, int shiftedCode, string? text)
    {
        int alternative = shifted ? ShiftedCode(plain, shiftedCode, text) : 0;
        char baseKey = TextKey(physical);
        if (alternative == 0 && (baseKey == 0 || baseKey == plain)) { return; }
        _ = value.Append(':');
        if (alternative != 0) { _ = value.Append(alternative); }
        if (baseKey != 0 && baseKey != plain) { _ = value.Append(':').Append((int)baseKey); }
    }

    private static int ShiftedCode(int plain, int shiftedCode, string? text)
    {
        if (shiftedCode > 0 && shiftedCode != plain) { return shiftedCode; }
        if (!string.IsNullOrEmpty(text) && Rune.TryGetRuneAt(text, 0, out var actual) && actual.Value != plain) { return actual.Value; }
        if (plain <= 127) { return Shifted((char)plain); }
        return Rune.TryCreate(plain, out var rune) ? Rune.ToUpperInvariant(rune).Value : 0;
    }

    private static string EncodeCsi(int code, char ending, int modifier, int eventType) => eventType == 1
        ? string.Create(CultureInfo.InvariantCulture, $"\u001b[{code};{modifier}{ending}")
        : string.Create(CultureInfo.InvariantCulture, $"\u001b[{code};{modifier}:{eventType}{ending}");

    private static (int Code, char Ending)? KittyFunction(Key key)
    {
        if (CursorFinal(key) is var cursor && cursor != 0) { return (1, cursor); }
        if (key is Key.F1 or Key.F2 or Key.F4) { return (1, (char)('P' + key - Key.F1)); }
        if (key == Key.F3) { return (13, '~'); }
        int code = TildeCode(key);
        return code == 0 ? null : (code, '~');
    }

    private static int UnicodeCode(Key key, bool allKeys) => key switch
    {
        Key.Escape => 27,
        Key.Enter => 13,
        Key.Tab => 9,
        Key.Backspace => 127,
        Key.CapsLock => 57358,
        Key.ScrollLock => 57359,
        Key.NumLock => 57360,
        Key.PrintScreen => 57361,
        Key.Pause => 57362,
        Key.ContextMenu => 57363,
        >= Key.F13 and <= Key.F24 => 57376 + key - Key.F13,
        Key.MediaPlayPause => 57430,
        Key.MediaStop => 57432,
        Key.MediaNextTrack => 57435,
        Key.MediaPreviousTrack => 57436,
        Key.VolumeDown => 57438,
        Key.VolumeUp => 57439,
        Key.VolumeMute => 57440,
        Key.LeftShift when allKeys => 57441,
        Key.LeftControl when allKeys => 57442,
        Key.LeftAlt when allKeys => 57443,
        Key.LeftMeta when allKeys => 57444,
        Key.RightShift when allKeys => 57447,
        Key.RightControl when allKeys => 57448,
        Key.RightAlt when allKeys => 57449,
        Key.RightMeta when allKeys => 57450,
        _ => 0,
    };

    private static int LockBits(KeyboardLocks locks) =>
        (locks.HasFlag(KeyboardLocks.Caps) ? 64 : 0) + (locks.HasFlag(KeyboardLocks.Num) ? 128 : 0);

    private static bool IsTextKeypad(Key key) => key is >= Key.Numpad0 and < Key.NumpadEnter;

    private static int KeypadCode(Key key, Key physical, bool allKeys)
    {
        if (key == Key.NumpadEnter) { return 57414; }
        if (IsTextKeypad(key)) { return allKeys ? KeypadTextCode(key) : 0; }
        if (!IsTextKeypad(physical)) { return 0; }
        return key switch
        {
            Key.Left => 57417,
            Key.Right => 57418,
            Key.Up => 57419,
            Key.Down => 57420,
            Key.PageUp => 57421,
            Key.PageDown => 57422,
            Key.Home => 57423,
            Key.End => 57424,
            Key.Insert => 57425,
            Key.Delete => 57426,
            _ => 0,
        };
    }

    private static int KeypadTextCode(Key key) => key switch
    {
        >= Key.Numpad0 and <= Key.Numpad9 => 57399 + key - Key.Numpad0,
        Key.NumpadDecimal => 57409,
        Key.NumpadDivide => 57410,
        Key.NumpadMultiply => 57411,
        Key.NumpadSubtract => 57412,
        Key.NumpadAdd => 57413,
        _ => 0,
    };

    private static int TextCode(Key key, KeyTextStroke stroke)
    {
        char fallback = TextKey(key);
        if (fallback == 0 && key != Key.None) { return 0; }
        return Rune.TryCreate(stroke.Code, out var rune) && !Rune.IsControl(rune) ? stroke.Code : fallback;
    }

    private static char TextKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (char)('a' + key - Key.A),
        >= Key.Digit0 and <= Key.Digit9 => (char)('0' + key - Key.Digit0),
        Key.Space => ' ',
        Key.Minus => '-',
        Key.Equal => '=',
        Key.LeftBracket => '[',
        Key.RightBracket => ']',
        Key.Backslash or Key.IntlBackslash => '\\',
        Key.Semicolon => ';',
        Key.Apostrophe => '\'',
        Key.Grave => '`',
        Key.Comma => ',',
        Key.Period => '.',
        Key.Slash => '/',
        _ => '\0',
    };

    private static char ControlAscii(char value) => value switch
    {
        >= 'a' and <= 'z' => (char)(value - 'a' + 1),
        ' ' or '2' or '@' => '\0',
        '[' or '3' => '\x1b',
        '\\' or '4' => '\x1c',
        ']' or '5' => '\x1d',
        '^' or '~' or '6' => '\x1e',
        '_' or '/' or '7' => '\x1f',
        '?' or '8' => '\x7f',
        _ => value,
    };

    private static char Shifted(char value)
    {
        if (value is >= 'a' and <= 'z') { return char.ToUpperInvariant(value); }
        int index = "1234567890-`=[]\\;',./".IndexOf(value, StringComparison.Ordinal);
        return index < 0 ? value : "!@#$%^&*()_~+{}|:\"<>?"[index];
    }
}
