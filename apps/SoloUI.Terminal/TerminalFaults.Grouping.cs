using System.Diagnostics;
using System.Globalization;

namespace SoloUI.Terminal;

internal sealed partial class TerminalFaults
{
    // A UI thread owns presentation. Background callbacks can use the process sink only for recording and posting.
    private static TerminalFaults? _process;
    private readonly object _gate = new();
    private readonly Dictionary<(Type, string), Incident> _recent = [];
    private readonly ManualResetEventSlim _cooldown = new(false);

    private sealed class Incident(string? path, string snapshot)
    {
        internal string? Path => path;
        internal long Count = 1;
        internal long Written = 1;
        internal long Last = Environment.TickCount64;

        internal void Flush()
        {
            if (path is null || Count == Written) { return; }
            try
            {
                // Open existing only, so another window's retention pass cannot be undone.
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream);
                writer.Write(snapshot);
                writer.WriteLine(FormattableString.Invariant($"occurrences={Count}"));
                writer.Flush();
                Written = Count;
                Last = Environment.TickCount64;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { }
        }
    }

    internal void FlushReports()
    {
        lock (_gate) { foreach (var item in _recent.Values) { item.Flush(); } }
    }

    private string? Record(Exception error, string operation, out bool first)
    {
        first = true;
        try
        {
            var key = (error.GetType(), new StackTrace(error, false).GetFrame(0)?.ToString() ?? operation);
            lock (_gate)
            {
                if (_recent.TryGetValue(key, out var previous))
                {
                    first = false;
                    previous.Count++;
                    if (Environment.TickCount64 - previous.Last >= 3000) { previous.Flush(); }
                    return previous.Path;
                }
                if (_recent.Count >= Limit) { _recent.Remove(_recent.Keys.First()); }
                string snapshot = Capture(error, operation);
                string? path = null;
                try { path = Save(_directory, snapshot + "occurrences=1" + Environment.NewLine); }
                finally { _recent[key] = new Incident(path, snapshot); }
                return path;
            }
        }
        catch (Exception secondary) when (secondary is not StackOverflowException) { return null; }
    }

    internal static void ReportWorker(Exception error, string operation)
    {
        try
        {
            if (Volatile.Read(ref _process) is { } sink)
            {
                string? path = sink.Record(error, operation, out bool first);
                if (first) { sink._application.Dispatcher.Post(() => sink.Notify(path, null, false)); }
            }
            else
            {
                // The console handoff listener can start before there is an application.
                Save(DirectoryPath, string.Create(CultureInfo.InvariantCulture,
                    $"utc={DateTimeOffset.UtcNow:O} operation={operation} thread={Environment.CurrentManagedThreadId}\n") +
                    $"exception={error.GetType().FullName}\n{new StackTrace(error, false)}");
            }
        }
        catch (Exception secondary) when (secondary is not StackOverflowException) { }
    }

    private void RecoverTurn(Exception error, string operation)
    {
        // A broken native wait or pending frame may fail before it can consume the event.
        if (!Refuse(error, operation)) { _cooldown.Wait(50); }
    }

    private void Notify(string? path, TerminalView? pane, bool isolate)
    {
        string status = isolate ? "Pane paused." : "Operation refused.";
        string notice = path is null ? $"{status} Report could not be saved." : $"{status} See SoloTerm crash reports in {_directory}";
        pane ??= Windows().OrderByDescending(w => w.IsActive).Select(w => w.NotificationPane()).FirstOrDefault(v => v is not null);
        if (pane is null) { System.Console.Error.WriteLine(notice); }
        else if (isolate) { pane.Pause(notice); }
        else { pane.ShowFeedback(notice); }
    }
}
