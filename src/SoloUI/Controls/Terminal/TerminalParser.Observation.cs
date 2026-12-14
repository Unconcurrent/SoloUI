using System.Buffers.Text;
using System.Text;

namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser
{
    private long _byteOffset;
    private long _codeStart;
    private string _codeFamily = "esc";

    internal Action<TerminalControlCode>? CodeObserved { get; set; }

    private void ReportControl(byte value, bool handled) =>
        CodeObserved?.Invoke(new("c0", handled ? "handled" : "ignored", _byteOffset - 1, _byteOffset, value, null, null));

    private void ReportSequence(string disposition, byte? final = null, long? end = null)
    {
        if (CodeObserved is not { } observer) return;
        string? parameters = null;
        int? command = null;
        var sequence = _sequence.AsSpan(0, _length);
        if (_codeFamily == "csi") parameters = Encoding.ASCII.GetString(sequence);
        else if (_codeFamily == "osc" && Utf8Parser.TryParse(sequence, out int number, out int consumed) &&
            (consumed == sequence.Length || sequence[consumed] == ';')) command = number;
        observer(new(_codeFamily, disposition, _codeStart, end ?? _byteOffset, final, parameters, command));
    }

    private void BeginObservedEscape(long start)
    {
        _codeStart = start;
        _codeFamily = "esc";
        _mode = Mode.Escape;
    }
}

internal readonly record struct TerminalControlCode(string Family, string Disposition, long Start, long End, byte? Final,
    string? Parameters, int? Command);
