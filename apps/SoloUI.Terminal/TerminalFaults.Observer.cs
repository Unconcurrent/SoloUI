using System.Diagnostics;
using System.Globalization;
using System.Text;
using SoloUI.Terminal.Platform;

namespace SoloUI.Terminal;

internal sealed partial class TerminalFaults
{
    internal const string ObserverArgument = "--observe-terminal";
    private Process? _observer;
    private Timer? _timer;
    private volatile string? _lastWindows;
    private int _sampling;

    internal void StartObserver(string? executable = null)
    {
        try
        {
            var start = SessionLink.HelperStart(executable ?? Environment.ProcessPath ?? throw new IOException(), ObserverArgument);
            start.RedirectStandardInput = true;
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            _observer = Process.Start(start);
            if (_observer is null) { throw new IOException("Could not start the crash observer."); }
            _observer.StandardInput.WriteLine(_directory);
            _observer.StandardInput.Flush();
            _timer = new Timer(Sample, null, TimeSpan.Zero, TimeSpan.FromSeconds(3));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Refuse(e, "crash observer");
        }
    }

    private void Sample(object? unused)
    {
        if (Interlocked.Exchange(ref _sampling, 1) != 0) { return; }
        try { _application.Dispatcher.Post(CollectWindows); }
        catch (Exception error) when (error is not StackOverflowException)
        {
            Volatile.Write(ref _sampling, 0);
            if (_observer is not null) { Write(error, "crash observer"); }
        }
    }

    private void CollectWindows()
    {
        try
        {
            if (_observer is null) { return; }
            var text = new StringBuilder();
            var windows = Windows().ToArray();
            text.AppendLine(CultureInfo.InvariantCulture, $"windows={windows.Length} uiThread={_thread}");
            for (int i = 0; i < windows.Length && text.Length < 40000; i++) { windows[i].AppendState(text, i); }
            _lastWindows = text.ToString();
            ThreadPool.QueueUserWorkItem(PublishSample);
        }
        catch (Exception error) when (error is not StackOverflowException)
        {
            Volatile.Write(ref _sampling, 0);
            Write(error, "window sample");
        }
    }

    private void PublishSample(object? unused)
    {
        try
        {
            FlushReports();
            string snapshot = Capture(null, "last sample");
            if (_observer is { } observer)
            {
                lock (observer)
                {
                    if (observer != _observer) { return; }
                    observer.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(snapshot)));
                    observer.StandardInput.Flush();
                }
            }
        }
        catch (Exception error) when (error is not StackOverflowException)
        {
            _timer?.Dispose();
            Write(error, "crash observer");
        }
        finally { Volatile.Write(ref _sampling, 0); }
    }

    private void StopObserver()
    {
        _timer?.Dispose();
        if (Interlocked.Exchange(ref _observer, null) is not { } observer) { return; }
        lock (observer)
        {
            try
            {
                observer.StandardInput.WriteLine("closed");
                observer.StandardInput.Close();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
            finally { observer.Dispose(); }
        }
    }

    // Native faults and forced termination cannot safely run managed handlers. The observer owns no terminal data.
    internal static int Observe(int pid)
    {
        try
        {
            using var input = new StreamReader(System.Console.OpenStandardInput());
            if (input.ReadLine() is not { } directory) { return 1; }
            using var process = FindProcess(pid);
            string last = "No completed sample.";
            try
            {
                while (input.ReadLine() is { } line)
                {
                    if (line == "closed") { return 0; }
                    last = Encoding.UTF8.GetString(Convert.FromBase64String(line));
                }
            }
            catch (Exception failure) when (failure is IOException or FormatException)
            {
                // A broken pipe or an incomplete final packet still leaves the previous complete sample.
            }
            var now = DateTimeOffset.UtcNow;
            string reason = "unexpected process loss";
            try
            {
                if (process is not null && OperatingSystem.IsWindows() && process.WaitForExit(2000))
                {
                    reason += FormattableString.Invariant($" exit=0x{process.ExitCode:X8}");
                }
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // The kernel can retire the process before the observer learns its exit status.
            }
            string when = FormattableString.Invariant($"utc={now:O} local={now.ToLocalTime():O}");
            Save(directory, $"{when}\n{reason}\nLast completed sample follows. Faulting thread and stack unavailable.\n{last}");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return 1; }
    }

    private static Process? FindProcess(int pid)
    {
        try
        {
            var process = Process.GetProcessById(pid);
            if (OperatingSystem.IsWindows()) { _ = process.Handle; }
            return process;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
