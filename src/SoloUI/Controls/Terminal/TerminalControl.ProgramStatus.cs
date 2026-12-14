using System.Globalization;
using System.Text;

namespace SoloUI.Controls.Terminal;

internal enum ProgramState : byte { Idle, Done, Working, Blocked, Error }

internal readonly record struct ProgramStatus(ProgramState State, int? Progress, string? Title, string? Message, string? Application = null)
{
    internal bool Completed => State is ProgramState.Done or ProgramState.Error;

    internal string Label => State switch
    {
        ProgramState.Idle => "Idle",
        ProgramState.Working => "Working",
        ProgramState.Blocked => "Waiting for input",
        ProgramState.Done => "Finished",
        _ => "Failed",
    };

    internal string Description
    {
        get
        {
            string caption = Progress is { } progress ? FormattableString.Invariant($"{Label}, {progress}%") : Label;
            if (Title is not null) { caption = $"{Title}. {caption}"; }
            return Message is null ? caption : $"{caption}. {Message}";
        }
    }
}

public partial class TerminalControl
{
    private static readonly Encoding _statusUtf8 = new UTF8Encoding(false, true);
    private const int _statusRecordLimit = 64;
    private readonly Dictionary<string, StatusRecord> _programRecords = new(StringComparer.Ordinal);
    private long _programRevision;

    internal ProgramStatus? ReportedProgramStatus { get; private set; }

    internal virtual void ProgramStatusChanged() { }
    internal virtual void ShellActivityChanged(bool running) { }

    private void ReportProgramStatus(string payload)
    {
        if (payload == "?")
        {
            QueueReply("\u001b]7501;?\u001b\\");
            return;
        }
        if (!TryParseStatus(payload, out string id, out var status, out string? application)) { return; }
        if (status is { } record)
        {
            if (_programRecords.Count == _statusRecordLimit && !_programRecords.ContainsKey(id))
            {
                _programRecords.Remove(_programRecords.MinBy(pair => pair.Value.Revision).Key);
            }
            _programRecords[id] = new(record, application, ++_programRevision);
        }
        else
        {
            var prefix = id + "/";
            RemoveProgramRecords((key, _) => id.Length == 0 || key == id || key.StartsWith(prefix, StringComparison.Ordinal));
            return;
        }
        RefreshProgramStatus();
    }

    internal void AcknowledgeProgramStatus() => RemoveProgramRecords(static (_, record) => record.Status.Completed);
    private void EndProgramStatus() => RemoveProgramRecords(static (_, record) => !record.Status.Completed);
    private void ResetProgramStatus()
    {
        _programRecords.Clear();
        RefreshProgramStatus();
    }

    private void RemoveProgramRecords(Func<string, StatusRecord, bool> matches)
    {
        foreach (var pair in _programRecords)
        {
            if (matches(pair.Key, pair.Value)) { _programRecords.Remove(pair.Key); }
        }
        RefreshProgramStatus();
    }

    private void RefreshProgramStatus()
    {
        ProgramStatus? next = null;
        if (_programRecords.Count > 0)
        {
            var report = _programRecords.MaxBy(pair => (pair.Value.Status.State, pair.Value.Revision));
            next = report.Value.Status with { Application = ReportApplication(report.Key) };
        }
        if (next == ReportedProgramStatus) { return; }
        ReportedProgramStatus = next;
        ProgramStatusChanged();
    }

    private string? ReportApplication(string id)
    {
        while (true)
        {
            if (_programRecords.TryGetValue(id, out var report) && report.Application is { } value) { return value; }
            if (id.Length == 0) { return null; }
            int parent = id.AsSpan().LastIndexOf('/');
            id = parent < 0 ? string.Empty : id[..parent];
        }
    }

    private static bool TryParseStatus(string payload, out string id, out ProgramStatus? record, out string? application)
    {
        id = string.Empty;
        application = null;
        record = null;
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string pair in payload.Split(':'))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0) { continue; }
            string key = pair[..equals].Trim();
            string value = pair[(equals + 1)..].Trim();
            if (key.Length > 16) { return false; }
            if (key.Length == 0 || !key.All(ch => ch is >= 'a' and <= 'z') || !value.All(IsStatusValue)) { continue; }
            fields[key] = value;
        }

        id = fields.GetValueOrDefault("id", string.Empty);
        application = fields.GetValueOrDefault("app");
        if ((fields.ContainsKey("id") && !ValidStatusId(id)) ||
            !TryStatusText(fields.GetValueOrDefault("title"), 256, out string? title) ||
            !TryStatusText(fields.GetValueOrDefault("msg"), 2732, out string? message)) { return false; }

        if (application is not null && !ValidStatusSegment(application)) { application = null; }
        string? state = fields.GetValueOrDefault("state");
        if (state == "clear") { return true; }
        ProgramState? parsed = state switch
        {
            "idle" => ProgramState.Idle,
            "working" => ProgramState.Working,
            "blocked" => ProgramState.Blocked,
            "done" => ProgramState.Done,
            "error" => ProgramState.Error,
            _ => null,
        };
        if (parsed is not { } kind) { return false; }
        int? progress = kind is ProgramState.Working or ProgramState.Blocked &&
            int.TryParse(fields.GetValueOrDefault("progress"), NumberStyles.None, CultureInfo.InvariantCulture, out int percent)
            && (uint)percent <= 100 ? percent : null;
        record = new(kind, progress, title, message);
        return true;
    }

    private static bool ValidStatusId(string id)
    {
        if (id.Length is 0 or > 128) { return false; }
        var parts = id.Split('/');
        return parts.Length <= 8 && parts.All(ValidStatusSegment);
    }

    private static bool ValidStatusSegment(string part) =>
        part.Length is > 0 and <= 32 && part.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '+' or '-');

    private static bool IsStatusValue(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or ',' or '+' or '/' or '=' or '-';

    private static bool TryStatusText(string? encoded, int limit, out string? text)
    {
        text = null;
        if (string.IsNullOrEmpty(encoded)) { return true; }
        if (encoded.Length > limit) { return false; }
        try
        {
            byte[] bytes = Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '='));
            if (bytes.Length > (limit == 256 ? 192 : 2048)) { return false; }
            var decoded = _statusUtf8.GetString(bytes);
            if (decoded.Any(char.IsControl)) { return false; }
            // Drop invisible format controls before using this external text in a native window title or tooltip.
            text = string.Concat(decoded.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format));
            return true;
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException) { return false; }
    }

    private readonly record struct StatusRecord(ProgramStatus Status, string? Application, long Revision);
}
