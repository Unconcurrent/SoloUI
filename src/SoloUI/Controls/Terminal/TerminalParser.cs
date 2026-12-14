using System.Buffers;
using System.Text;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser(TerminalScreen screen, int? keyboardFlagCeiling = TerminalParser.AllKeyboardFlags)
{
    internal const int AllKeyboardFlags = 31;

    private enum Mode { Text, Escape, Charset, Csi, Osc, IgnoreString, StringEscape }

    private readonly byte[] _utf8 = new byte[4];
    private int _utf8Count;
    private byte[] _sequence = new byte[4096];
    private int _length;
    private bool _overflow;
    private Mode _mode;
    private Mode _stringMode;
    private bool _primaryDrawing, _secondaryDrawing, _secondaryActive, _designateSecondary;

    internal TerminalScreen Screen { get; } = screen;
    internal bool CursorVisible { get; private set; } = true;
    internal bool ApplicationCursor { get; private set; }
    internal bool ApplicationKeypad { get; private set; }
    internal bool BracketedPaste { get; private set; }
    internal bool ClipboardPasteEvents { get; private set; }
    internal bool FocusReporting { get; private set; }
    private bool _explicitFocusReporting;
    internal bool FocusReportingRestored => FocusReporting && !_explicitFocusReporting;
    internal bool SgrMouse { get; private set; }
    internal int MouseMode { get; private set; }
    internal Action<string>? Reply { get; set; }
    internal Action<int, string>? ColorCommand { get; set; }
    internal Action<char, int>? ColorStackCommand { get; set; }
    internal Action<string>? TitleChanged { get; set; }
    internal Action<string>? PointerCommand { get; set; }
    internal Action? PointerReset { get; set; }
    internal Action<string>? ProgramStatusCommand { get; set; }
    internal Action? ProgramPrompt { get; set; }
    internal Action<bool>? ShellActivity { get; set; }
    internal bool ExpectTopLevelShellActivity { get; set; }
    private bool _usesTopLevelShellActivity;
    internal Action? ProgramReset { get; set; }
    internal Action<string>? NotificationCommand { get; set; }
    internal Action<int, string>? ClipboardCommand { get; set; }
    internal Action? ClipboardReset { get; set; }
    internal Action? ClipboardCancel { get; set; }
    internal Func<bool>? ClipboardAvailable { get; set; }
    internal Action? Bell { get; set; }
    internal bool SynchronizedOutput { get; private set; }
    internal Action<bool>? SynchronizedOutputChanged { get; set; }

    internal void SetSynchronizedOutput(bool enabled)
    {
        if (SynchronizedOutput == enabled) { return; }
        SynchronizedOutput = enabled;
        SynchronizedOutputChanged?.Invoke(enabled);
    }

    internal void Feed(ReadOnlySpan<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            if (_mode == Mode.Text && _utf8Count == 0 && bytes.Length >= 4 && bytes[0] is >= 0x20 and <= 0x7e &&
                !(_secondaryActive ? _secondaryDrawing : _primaryDrawing))
            {
                int length = bytes.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7e);
                if (length < 0) { length = bytes.Length; }
                Screen.PutAscii(bytes[..length]);
                _byteOffset += length;
                bytes = bytes[length..];
            }
            else
            {
                _byteOffset++;
                Accept(bytes[0]);
                bytes = bytes[1..];
            }
        }
    }

    internal void Finish()
    {
        FlushText();
        if (_mode != Mode.Text) ReportSequence("incomplete");
        _mode = Mode.Text;
        SetSynchronizedOutput(false);
    }

    private void Accept(byte value)
    {
        switch (_mode)
        {
            case Mode.Text: ReadText(value); break;
            case Mode.Escape: ReadEscape(value); break;
            case Mode.Charset:
                if (_designateSecondary) { _secondaryDrawing = value == '0'; }
                else { _primaryDrawing = value == '0'; }
                _mode = Mode.Text;
                ReportSequence(value is (byte)'0' or (byte)'B' ? "handled" : "ignored", value);
                break;
            case Mode.Csi: ReadCsi(value); break;
            case Mode.Osc or Mode.IgnoreString: ReadString(value); break;
            case Mode.StringEscape:
                if (value == 0x5c) { EndString(_stringMode); }
                else
                {
                    if (_stringMode == Mode.Osc && IsClipboardString()) { ClipboardCancel?.Invoke(); }
                    ReportSequence("cancelled", end: _byteOffset - 2);
                    BeginObservedEscape(_byteOffset - 2);
                    ReadEscape(value);
                }
                break;
        }
    }

    private void ReadText(byte value)
    {
        if (value < 128)
        {
            FlushText();
            if (value == 0x1b) { BeginObservedEscape(_byteOffset - 1); }
            else if (value < 0x20) { ExecuteControl(value); }
            else if (value != 0x7f) { Screen.Put(new Rune(MapAscii(value))); }
            return;
        }

        _utf8[_utf8Count++] = value;
        while (_utf8Count > 0)
        {
            var status = Rune.DecodeFromUtf8(_utf8.AsSpan(0, _utf8Count), out Rune rune, out int consumed);
            if (status == OperationStatus.NeedMoreData) { return; }
            Screen.Put(rune);
            _utf8Count -= consumed;
            _utf8.AsSpan(consumed, _utf8Count).CopyTo(_utf8);
        }
    }

    private void FlushText()
    {
        if (_utf8Count == 0) { return; }
        Screen.Put(Rune.ReplacementChar);
        _utf8Count = 0;
    }

    private void ExecuteControl(byte value)
    {
        switch (value)
        {
            case 7: Bell?.Invoke(); break;
            case 8: Screen.Backspace(); break;
            case 9: Screen.Tab(1); break;
            case 10 or 11 or 12: Screen.Index(); break;
            case 13: Screen.CarriageReturn(); break;
            case 14: _secondaryActive = true; break;
            case 15: _secondaryActive = false; break;
            default: ReportControl(value, handled: false); return;
        }
        ReportControl(value, handled: true);
    }

    private char MapAscii(byte value)
    {
        const string drawing = "◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·";
        bool drawingSet = _secondaryActive ? _secondaryDrawing : _primaryDrawing;
        return drawingSet && value is >= 0x60 and <= 0x7e ? drawing[value - 0x60] : (char)value;
    }

    private void ReadEscape(byte value)
    {
        _mode = Mode.Text;
        switch (value)
        {
            case (byte)'[': Begin(Mode.Csi, "csi"); return;
            case (byte)']': Begin(Mode.Osc, "osc"); return;
            case (byte)'P': Begin(Mode.IgnoreString, "dcs"); return;
            case (byte)'_': Begin(Mode.IgnoreString, "apc"); return;
            case (byte)'^': Begin(Mode.IgnoreString, "pm"); return;
            case (byte)'X': Begin(Mode.IgnoreString, "sos"); return;
            case (byte)'(' or (byte)')':
                _designateSecondary = value == ')';
                _mode = Mode.Charset;
                return;
            case (byte)'7': Screen.SaveCursor(); break;
            case (byte)'8': Screen.RestoreCursor(); break;
            case (byte)'D': Screen.Index(); break;
            case (byte)'E': Screen.CarriageReturn(); Screen.Index(); break;
            case (byte)'H': Screen.MarkTab(); break;
            case (byte)'M': Screen.ReverseIndex(); break;
            case (byte)'=': ApplicationKeypad = true; break;
            case (byte)'>': ApplicationKeypad = false; break;
            case (byte)'c': ResetModes(); break;
            case 0x1b:
                ReportSequence("cancelled", end: _byteOffset - 1);
                BeginObservedEscape(_byteOffset - 1);
                return;
            default:
                ReportSequence(value is 0x18 or 0x1a ? "cancelled" : "ignored", value);
                return;
        }
        ReportSequence("handled", value);
    }

    private void Begin(Mode mode, string family)
    {
        _mode = mode;
        _codeFamily = family;
        _length = 0;
        _overflow = false;
    }

    private void Append(byte value)
    {
        if (_length == 4096)
        {
            if (_mode != Mode.Osc || !IsClipboardString()) { _overflow = true; return; }
            if (_sequence.Length == 4096) { Array.Resize(ref _sequence, 8192); }
        }
        if (_length < _sequence.Length) { _sequence[_length++] = value; }
        else { _overflow = true; }
    }

    private void ReadCsi(byte value)
    {
        if (value == 0x1b)
        {
            ReportSequence("cancelled", end: _byteOffset - 1);
            BeginObservedEscape(_byteOffset - 1);
            return;
        }
        if (value is 0x18 or 0x1a) { _mode = Mode.Text; ReportSequence("cancelled"); return; }
        if (value < 0x20) { ExecuteControl(value); return; }
        if (value is >= 0x40 and <= 0x7e)
        {
            _mode = Mode.Text;
            string disposition = _overflow ? "overLimit" : ExecuteCsi(_sequence.AsSpan(0, _length), value);
            ReportSequence(disposition, value);
        }
        else if (value != 0x7f) { Append(value); }
    }

    private void ReadString(byte value)
    {
        if (value == 0x1b)
        {
            _stringMode = _mode;
            _mode = Mode.StringEscape;
        }
        else if (value == 7 && _mode == Mode.Osc) { EndString(_mode); }
        else if (value is 0x18 or 0x1a)
        {
            if (_mode == Mode.Osc && IsClipboardString()) { ClipboardCancel?.Invoke(); }
            _mode = Mode.Text;
            ReportSequence("cancelled");
        }
        else if (_mode == Mode.Osc) { Append(value); }
    }

    private bool IsClipboardString() => _sequence.AsSpan(0, _length).StartsWith("5522;"u8);

    private void EndString(Mode mode)
    {
        _mode = Mode.Text;
        if (mode != Mode.Osc) { ReportSequence("ignored"); return; }
        var sequence = _sequence.AsSpan(0, _length);
        if (sequence.StartsWith("7;"u8))
        {
            WorkingDirectoryChanged?.Invoke(_overflow ? string.Empty : ReadDirectoryPayload(sequence[2..]));
            ReportSequence(_overflow ? "overLimit" : "handled");
            return;
        }
        if (_overflow)
        {
            if (IsClipboardString()) { ClipboardCancel?.Invoke(); }
            ReportSequence("overLimit");
            return;
        }
        string text = Encoding.UTF8.GetString(sequence);
        int separator = text.IndexOf(';', StringComparison.Ordinal);
        var command = separator < 0 ? text.AsSpan() : text.AsSpan(0, separator);
        if (int.TryParse(command, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out int operation) &&
            operation is 4 or 10 or 11 or 12 or 17 or 19 or 21 or 104 or 110 or 111 or 112 or 117 or 119 or 30001 or 30101)
        {
            ColorCommand?.Invoke(operation, separator < 0 ? string.Empty : text[(separator + 1)..]);
            ReportSequence("handled");
            return;
        }
        if (separator < 0) { ReportSequence(command.IsEmpty ? "malformed" : "ignored"); return; }
        if (DispatchProgramOsc(command, text.AsSpan(separator + 1))) { ReportSequence("handled"); return; }
        if (command.SequenceEqual("0") || command.SequenceEqual("2"))
        {
            TitleChanged?.Invoke(text[(separator + 1)..]);
            ReportSequence("handled");
            return;
        }
        if (!command.SequenceEqual("8")) { ReportSequence("ignored"); return; }
        int linkStart = text.IndexOf(';', separator + 1);
        if (linkStart >= 0) { Screen.Link = linkStart + 1 < text.Length ? text[(linkStart + 1)..] : null; }
        ReportSequence(linkStart >= 0 ? "handled" : "malformed");
    }

    private bool DispatchProgramOsc(ReadOnlySpan<char> command, ReadOnlySpan<char> payload)
    {
        switch (command)
        {
            case "7501": ProgramStatusCommand?.Invoke(payload.ToString()); return true;
            case "133":
                if (payload.IsEmpty || payload.Length > 1 && payload[1] != ';') { return true; }
                char marker = payload[0];
                if (marker == 'A') { ProgramPrompt?.Invoke(); }
                // Once the installed hook reports in, nested applications cannot complete its command.
                if (ExpectTopLevelShellActivity && (marker is 'C' or 'D') && payload[1..].SequenceEqual(";soloterm=1"))
                {
                    _usesTopLevelShellActivity = true;
                    ShellActivity?.Invoke(marker == 'C');
                }
                else if (!_usesTopLevelShellActivity && marker is ('A' or 'B' or 'C' or 'D'))
                {
                    ShellActivity?.Invoke(marker == 'C');
                }
                return true;
            case "99": NotificationCommand?.Invoke(payload.ToString()); return true;
            case "52": ClipboardCommand?.Invoke(52, payload.ToString()); return true;
            case "5522": ClipboardCommand?.Invoke(5522, payload.ToString()); return true;
            case "22": PointerCommand?.Invoke(payload.ToString()); return true;
            default: return false;
        }
    }

    private void ResetModes()
    {
        SetSynchronizedOutput(false);
        Screen.Reset();
        _savedPrivateModes.Clear();
        PointerReset?.Invoke();
        ProgramReset?.Invoke();
        ClipboardReset?.Invoke();
        ClipboardPasteEvents = false;
        ColorStackCommand?.Invoke('c', 0);
        CursorVisible = true;
        ApplicationCursor = ApplicationKeypad = BracketedPaste = FocusReporting = SgrMouse = false;
        _explicitFocusReporting = false;
        _skipConptyFocusEnable = _conptyFocusProtocol;
        MouseMode = 0;
        _primaryKeyboardFlags = _alternateKeyboardFlags = 0;
        _primaryKeyboard.Clear();
        _alternateKeyboard.Clear();
        _primaryDrawing = _secondaryDrawing = _secondaryActive = false;
    }
}
