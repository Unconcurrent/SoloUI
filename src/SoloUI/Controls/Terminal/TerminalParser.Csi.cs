using System.Globalization;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser
{
    private readonly List<int> _primaryKeyboard = new();
    private readonly List<int> _alternateKeyboard = new();
    private int _primaryKeyboardFlags, _alternateKeyboardFlags;
    private int? _keyboardFlagCeiling = keyboardFlagCeiling;
    private List<int> _keyboardStack => Screen.IsAlternate ? _alternateKeyboard : _primaryKeyboard;
    internal int KeyboardFlags
    {
        get => Screen.IsAlternate ? _alternateKeyboardFlags : _primaryKeyboardFlags;
        private set
        {
            if (Screen.IsAlternate) { _alternateKeyboardFlags = value; }
            else { _primaryKeyboardFlags = value; }
        }
    }

    internal void BindKeyboardFlagCeiling(int ceiling)
    {
        if (_keyboardFlagCeiling.HasValue) { throw new InvalidOperationException("The keyboard flag ceiling is already set."); }
        _keyboardFlagCeiling = ceiling;
    }

    private string ExecuteCsi(ReadOnlySpan<byte> sequence, byte command)
    {
        byte prefix = 0;
        if (!sequence.IsEmpty && sequence[0] is (byte)'?' or (byte)'>' or (byte)'<' or (byte)'=')
        {
            prefix = sequence[0];
            sequence = sequence[1..];
        }

        if (prefix == '?' && command == 'p' && TryReportPrivateMode(sequence)) { return "handled"; }
        if (prefix == '?' && sequence.IsEmpty && command is (byte)'s' or (byte)'r')
        {
            SaveOrRestorePrivateModes(SideEffectFreeModes, command == 's');
            return "handled";
        }

        if (prefix == 0 && TryColorStackSequence(sequence, command)) { return "handled"; }

        bool unscroll = prefix == 0 && command == (byte)'T' && sequence.EndsWith("+"u8);
        if (unscroll) { sequence = sequence[..^1]; }
        Span<int> parameters = stackalloc int[64];
        Span<byte> separators = stackalloc byte[64];
        int count = ParseParameters(sequence, parameters, separators);
        if (count == 0) { return "malformed"; }
        var values = parameters[..count];
        char ending = (char)command;
        if (prefix == 0 && ending == 'm')
        {
            ApplyStyle(values, separators[..count]);
            return "handled";
        }
        if (separators[..count].Contains((byte)':')) { return "ignored"; }
        if (unscroll)
        {
            if (count == 1) { Screen.Unscroll(Math.Max(1, values[0])); }
            return count == 1 ? "handled" : "ignored";
        }
        if (prefix != 0)
        {
            return ExecutePrivate(prefix, ending, values) ? "handled" : "ignored";
        }
        return ExecuteStandardCsi(ending, values) ? "handled" : "ignored";
    }

    private bool ExecuteStandardCsi(char ending, ReadOnlySpan<int> values)
    {
        int first = Math.Max(1, values[0]);
        return MoveCursor(ending, first, values) || Edit(ending, first, values[0]) || Dispatch(ending, values);
    }

    private bool TryReportPrivateMode(ReadOnlySpan<byte> sequence)
    {
        if (sequence.SequenceEqual("2026$"u8))
        {
            Reply?.Invoke(SynchronizedOutput ? "\u001b[?2026;1$y" : "\u001b[?2026;2$y");
            return true;
        }
        if (sequence.SequenceEqual("5522$"u8))
        {
            int status = ReadPrivateMode(5522) switch { true => 1, false => 2, null => 0 };
            Reply?.Invoke(FormattableString.Invariant($"\u001b[?5522;{status}$y"));
            return true;
        }
        return false;
    }

    private bool TryColorStackSequence(ReadOnlySpan<byte> sequence, byte command)
    {
        if (command is not ((byte)'P' or (byte)'Q' or (byte)'R') || !sequence.EndsWith("#"u8)) { return false; }
        if (int.TryParse(sequence[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
        {
            ColorStackCommand?.Invoke((char)command, slot);
        }
        else if (sequence.Length == 1) { ColorStackCommand?.Invoke((char)command, 0); }
        return true;
    }

    private static int ParseParameters(ReadOnlySpan<byte> source, Span<int> destination, Span<byte> separators)
    {
        int size = 0, value = 0;
        foreach (byte next in source)
        {
            if (next is >= (byte)'0' and <= (byte)'9')
            {
                value = Math.Min(1_000_000, value * 10 + next - '0');
            }
            else if (next is (byte)';' or (byte)':')
            {
                if (size >= destination.Length - 1) { return 0; }
                separators[size] = next;
                destination[size++] = value;
                value = 0;
            }
            else { return 0; }
        }
        separators[size] = 0;
        destination[size++] = value;
        return size;
    }

    private bool MoveCursor(char ending, int first, ReadOnlySpan<int> values)
    {
        switch (ending)
        {
            case 'A': Screen.Move(-first, 0); break;
            case 'B' or 'e': Screen.Move(first, 0); break;
            case 'C' or 'a': Screen.Move(0, first); break;
            case 'D': Screen.Move(0, -first); break;
            case 'E': Screen.Move(first, 0); Screen.CarriageReturn(); break;
            case 'F': Screen.Move(-first, 0); Screen.CarriageReturn(); break;
            case 'G' or '`': Screen.SetColumn(first - 1); break;
            case 'd': Screen.SetRow(first - 1); break;
            case 'H' or 'f':
                Screen.CursorTo(first - 1, values.Length > 1 ? Math.Max(0, values[1] - 1) : 0);
                break;
            case 'I': Screen.Tab(first); break;
            case 'Z': Screen.Tab(-first); break;
            default: return false;
        }
        return true;
    }

    private bool Edit(char ending, int count, int raw)
    {
        switch (ending)
        {
            case 'J': Screen.EraseDisplay(raw); break;
            case 'K': Screen.EraseLine(raw); break;
            case '@': Screen.InsertCells(count); break;
            case 'P': Screen.DeleteCells(count); break;
            case 'X': Screen.EraseCells(count); break;
            case 'L': Screen.InsertLines(count); break;
            case 'M': Screen.DeleteLines(count); break;
            case 'S': Screen.ScrollUp(count); break;
            case 'T': Screen.ScrollDown(count); break;
            default: return false;
        }
        return true;
    }

    private bool Dispatch(char ending, ReadOnlySpan<int> values)
    {
        int raw = values[0];
        switch (ending)
        {
            case 'h' or 'l':
                if (values.Contains(4)) { Screen.Insert = ending == 'h'; }
                break;
            case 'r': Screen.SetMargins(Math.Max(0, raw - 1), values.Length > 1 && values[1] > 0 ? values[1] - 1 : Screen.Rows - 1); break;
            case 's': Screen.SaveCursor(); break;
            case 'u': Screen.RestoreCursor(); break;
            case 'g': Screen.ClearTabs(raw == 3); break;
            case 'c': Reply?.Invoke("\u001b[?1;2c"); break;
            case 'n': ReportStatus(raw, false); break;
            default: return false;
        }
        return true;
    }

    private bool ExecutePrivate(byte prefix, char ending, ReadOnlySpan<int> values)
    {
        if (ending == 'u')
        {
            UpdateKeyboard(prefix, values);
            return true;
        }
        if (prefix == '?')
        {
            if (ending is 'h' or 'l')
            {
                foreach (int value in values) { SetPrivate(value, ending == 'h'); }
            }
            else if (ending == 'n') { ReportStatus(values[0], true); }
            else if (ending is 's' or 'r') { SaveOrRestorePrivateModes(values, ending == 's'); }
            else return false;
        }
        else if (prefix == '>' && ending == 'c') { Reply?.Invoke("\u001b[>0;1;0c"); }
        else return false;
        return true;
    }

    private void ReportStatus(int request, bool dec)
    {
        if (request == 5 && !dec) { Reply?.Invoke("\u001b[0n"); }
        if (request != 6) { return; }
        int row = Screen.ReplyCursorRow + 1;
        int col = Screen.CursorColumn + 1;
        var marker = dec ? "?" : "";
        Reply?.Invoke(string.Create(CultureInfo.InvariantCulture, $"\u001b[{marker}{row};{col}R"));
    }

    private void SetPrivate(int id, bool enabled, bool restoring = false)
    {
        switch (id)
        {
            case 1: ApplicationCursor = enabled; break;
            case 6: Screen.Origin = enabled; Screen.CursorTo(0, 0); break;
            case 7: Screen.AutoWrap = enabled; break;
            case 25: CursorVisible = enabled; break;
            case 2026: SetSynchronizedOutput(enabled); break;
            case 47 or 1047: Screen.Alternate(enabled, preserveCursor: false); break;
            case 1048:
                if (enabled) { Screen.SaveCursor(); } else { Screen.RestoreCursor(); }
                break;
            case 1049: Screen.Alternate(enabled, preserveCursor: true); break;
            case 9 or 1000 or 1002 or 1003:
                if (enabled) { MouseMode = id; } else if (MouseMode == id) { MouseMode = 0; }
                break;
            case 1004: SetFocusReporting(enabled, restoring); break;
            case 1006: SgrMouse = enabled; break;
            case 2004: BracketedPaste = enabled; break;
            case 5522: ClipboardPasteEvents = enabled && ClipboardAvailable?.Invoke() == true; break;
        }
    }

    private void UpdateKeyboard(byte prefix, ReadOnlySpan<int> values)
    {
        int ceiling = _keyboardFlagCeiling.GetValueOrDefault();
        if (ceiling == 0)
        {
            if (prefix == '?') { Reply?.Invoke("\u001b[?0u"); }
            return;
        }
        int flags = values[0] & ceiling;
        switch (prefix)
        {
            case (byte)'?':
                Reply?.Invoke(string.Create(CultureInfo.InvariantCulture, $"\u001b[?{KeyboardFlags}u"));
                break;
            case (byte)'>':
                if (_keyboardStack.Count == 32) { _keyboardStack.RemoveAt(0); }
                _keyboardStack.Add(KeyboardFlags);
                KeyboardFlags = flags;
                break;
            case (byte)'<':
                for (int count = Math.Max(1, values[0]); count > 0; count--)
                {
                    int last = _keyboardStack.Count - 1;
                    if (last < 0) { KeyboardFlags = 0; break; }
                    KeyboardFlags = _keyboardStack[last];
                    _keyboardStack.RemoveAt(last);
                }
                break;
            case (byte)'=':
                KeyboardFlags = values.Length < 2 ? flags : values[1] switch
                {
                    2 => KeyboardFlags | flags,
                    3 => KeyboardFlags & ~flags,
                    _ => flags,
                };
                break;
        }
    }
}
