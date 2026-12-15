namespace SoloUI.Controls.Terminal;

internal readonly record struct TerminalModes(bool Alternate, bool Cursor, bool Keypad, bool Paste, bool Focus,
    bool Sgr, int Mouse, bool Visible, bool Wrap, bool Origin, int PrimaryKeys, int AlternateKeys);

internal sealed partial class TerminalParser
{
    // In the shell owner only. Observe mode changes across packet and history boundaries.
    // Skip printable data, drawing, replies and arbitrary string commands.
    internal void TrackModes(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            if (_mode == Mode.Text)
            {
                int escape = bytes.IndexOf((byte)0x1b);
                if (escape < 0) { return; }
                bytes = bytes[(escape + 1)..];
                _mode = Mode.Escape;
                continue;
            }
            byte value = bytes[0];
            bytes = bytes[1..];
            if (value == 0x1b) { _mode = Mode.Escape; }
            else if (_mode == Mode.Escape)
            {
                _mode = Mode.Text;
                switch (value)
                {
                    case (byte)'[': Begin(Mode.Csi, "CSI"); break;
                    case (byte)'=': ApplicationKeypad = true; break;
                    case (byte)'>': ApplicationKeypad = false; break;
                    case (byte)'c': ResetModes(); break;
                }
            }
            else if (value is 0x18 or 0x1a) { _mode = Mode.Text; }
            else if (value is >= 0x40 and <= 0x7e)
            {
                _mode = Mode.Text;
                if (!_overflow && _length > 0 &&
                    (_sequence[0] == '?' && (char)value is 'h' or 'l' or 's' or 'r' ||
                     value == 'u' && (char)_sequence[0] is '>' or '<' or '='))
                {
                    ExecuteCsi(_sequence.AsSpan(0, _length), value);
                }
            }
            else if (value is >= 0x20 and not 0x7f) { Append(value); }
        }
    }

    internal TerminalModes Modes => new(Screen.IsAlternate, ApplicationCursor, ApplicationKeypad, BracketedPaste,
        FocusReporting, SgrMouse, MouseMode, CursorVisible, Screen.AutoWrap, Screen.Origin,
        _primaryKeyboardFlags, _alternateKeyboardFlags);

    internal void RestoreModes(TerminalModes modes)
    {
        Screen.Alternate(modes.Alternate, preserveCursor: true);
        Screen.AutoWrap = modes.Wrap;
        Screen.Origin = modes.Origin;
        ApplicationCursor = modes.Cursor;
        ApplicationKeypad = modes.Keypad;
        BracketedPaste = modes.Paste;
        SetFocusReporting(modes.Focus, restoring: true);
        SgrMouse = modes.Sgr;
        MouseMode = modes.Mouse;
        CursorVisible = modes.Visible;
        _primaryKeyboardFlags = modes.PrimaryKeys;
        _alternateKeyboardFlags = modes.AlternateKeys;
    }
}

public partial class TerminalControl
{
    internal void RestoreModes(TerminalModes modes) => _parser.RestoreModes(modes);
}
