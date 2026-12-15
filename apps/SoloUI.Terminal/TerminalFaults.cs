using System.Diagnostics;
using static System.Globalization.CultureInfo;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using SoloUI.Terminal.Platform;

namespace SoloUI.Terminal;

// Never format exceptions, command arguments, terminal strings or user-defined labels.
internal sealed partial class TerminalFaults : IDisposable
{
    internal const int Limit = 10;
    [ThreadStatic] private static TerminalFaults? _current;
    internal static TerminalFaults? Current => _current;
    private readonly Application _application;
    private readonly string _directory;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private bool _reporting;
    internal string? Recovery { get; init; }

    internal TerminalFaults(Application application, string? directory = null)
    {
        _current = this;
        _application = application;
        _directory = directory ?? DirectoryPath;
        application.RecoverTurn = failure => Refuse(failure, "platform or frame");
        application.UnhandledException += DispatchFailure;
        AppDomain.CurrentDomain.UnhandledException += Fatal;
        TaskScheduler.UnobservedTaskException += Background;
    }

    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoloTerm", "Crashes");

    public void Dispose()
    {
        StopObserver();
        if (_current == this) { _current = null; }
        _application.RecoverTurn = null;
        _application.UnhandledException -= DispatchFailure;
        AppDomain.CurrentDomain.UnhandledException -= Fatal;
        TaskScheduler.UnobservedTaskException -= Background;
    }

    private void Fatal(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception error && Write(error, "unhandled") is not null) { StopObserver(); }
    }

    private void Background(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        Write(e.Exception, "background");
    }

    internal static void Command<T>(TerminalView? pane, TerminalAction action, T state, Action<TerminalView?, TerminalAction, T> run)
    {
        try { run(pane, action, state); }
        catch (Exception failure) when (Current is { } faults)
        {
            faults.Refuse(failure, action.ToString(), pane);
        }
    }

    private ValueTask DispatchFailure(object sender, ApplicationExceptionEventArgs e)
    {
        e.Handled = true;
        Refuse(e.Exception, "dispatch");
        return default;
    }

    internal void Refuse(Exception error, string operation, TerminalView? pane = null, bool isolate = false)
    {
        if (_reporting) { return; }
        _reporting = true;
        try
        {
            string? path = Write(error, operation);
            string status = isolate ? "Pane paused." : "Operation refused.";
            string notice = path is null ? $"{status} Report could not be saved." : $"{status} Report saved to {path}";
            pane ??= Windows().OrderByDescending(w => w.IsActive).Select(w => w.NotificationPane()).FirstOrDefault(v => v is not null);
            if (pane is null) { System.Console.Error.WriteLine(notice); }
            else if (isolate) { pane.Pause(notice); }
            else { pane.ShowFeedback(notice); }
        }
        catch (Exception secondary) when (secondary is not StackOverflowException)
        {
            // A failing presentation must not recursively enter the failed operation.
        }
        finally { _reporting = false; }
    }

    private IEnumerable<TerminalWindow> Windows() => _application.Hosts.Select(h => h.Window).OfType<TerminalWindow>();

    internal string? Write(Exception error, string operation)
    {
        try { return Save(_directory, Capture(error, operation)); }
        catch (Exception secondary) when (secondary is not StackOverflowException) { return null; }
    }

    private string Capture(Exception? error, string operation)
    {
        try
        {
            var state = new StringBuilder();
            var now = DateTimeOffset.UtcNow;
            state.AppendLine(InvariantCulture, $"utc={now:O} local={now.ToLocalTime():O}");
            state.AppendLine(InvariantCulture, $"operation={operation} thread={Environment.CurrentManagedThreadId}");
            var commit = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "SoloTermCommit")?.Value;
            state.AppendLine(InvariantCulture,
                $"version={Program.ReleaseVersion} commit={commit} os={RuntimeInformation.OSDescription}");
            state.AppendLine(InvariantCulture,
                $"architecture={RuntimeInformation.ProcessArchitecture} logicalCores={Environment.ProcessorCount}");
            state.AppendLine(InvariantCulture, $"workingSet={Environment.WorkingSet} managedHeap={GC.GetTotalMemory(false)}");
            state.AppendLine(InvariantCulture, $"gc={GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}");
            try { MachineInfo.Append(state); }
            catch (Exception secondary) when (secondary is not StackOverflowException) { state.AppendLine("machine=unavailable"); }
            try
            {
                using var process = Process.GetCurrentProcess();
                var elapsed = now - process.StartTime.ToUniversalTime();
                state.AppendLine(InvariantCulture, $"uptime={elapsed:c} processCpu={process.TotalProcessorTime:c}");
            }
            catch (Exception secondary) when (secondary is not StackOverflowException) { state.AppendLine("process=unavailable"); }
            for (Exception? item = error; item is not null && state.Length < 24000; item = item.InnerException)
            {
                state.AppendLine(InvariantCulture, $"exception={item.GetType().FullName} code={item.HResult:X8}");
                var trace = new StackTrace(item, false).ToString();
                state.AppendLine(trace[..Math.Min(8192, trace.Length)]);
            }
            try
            {
                if (Environment.CurrentManagedThreadId == _thread)
                {
                    var windows = Windows().ToArray();
                    state.AppendLine(InvariantCulture, $"windows={windows.Length}");
                    for (int i = 0; i < windows.Length && state.Length < 40000; i++) { windows[i].AppendState(state, i); }
                }
                else { state.Append(_lastWindows); }
            }
            catch (Exception secondary) when (secondary is not StackOverflowException) { state.AppendLine("windowState=unavailable"); }
            return state.ToString();
        }
        catch (Exception secondary) when (secondary is not StackOverflowException) { return "diagnostics unavailable"; }
    }

    internal static string Save(string directory, string report)
    {
        Directory.CreateDirectory(directory);
        string name = FormattableString.Invariant($"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.txt");
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, report);
        try
        {
            foreach (string older in Directory.GetFiles(directory, "crash-*.txt").OrderDescending(StringComparer.Ordinal).Skip(Limit))
            {
                File.Delete(older);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return path;
    }
}
