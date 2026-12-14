using System.Diagnostics;

namespace SoloUI.Audio;

internal sealed class AudioOutputSignal
{
    private long _control;
    private long _supply;
    private Wait? _wait;

    internal (long Control, long Supply) Capture() => (Volatile.Read(ref _control), Volatile.Read(ref _supply));

    internal void ControlChanged()
    {
        Interlocked.Increment(ref _control);
        if (Volatile.Read(ref _wait) is { } wait) { Signal(wait); }
    }

    internal void SupplyChanged()
    {
        Interlocked.Increment(ref _supply);
        if (Volatile.Read(ref _wait) is { IncludesSupply: true } wait) { Signal(wait); }
    }

    internal CancellationToken Prepare((long Control, long Supply) version, bool includesSupply)
    {
        var wait = _wait;
        if (wait is null || wait.IncludesSupply != includesSupply || wait.Cancellation.IsCancellationRequested)
        {
            wait = new Wait(includesSupply);
            Interlocked.Exchange(ref _wait, wait);
        }
        // An update must either signal this waiter or appear in this recheck.
        var current = Capture();
        if (current.Control != version.Control || includesSupply && current.Supply != version.Supply)
        {
            Signal(wait);
        }
        return wait.Cancellation.Token;
    }

    private static void Signal(Wait wait)
    {
        var pending = wait.Cancellation.CancelAsync();
        if (!pending.IsCompletedSuccessfully)
        {
            _ = pending.ContinueWith(static failed => Trace.TraceError("An audio output wake failed: {0}", failed.Exception),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    private sealed class Wait(bool includesSupply)
    {
        internal bool IncludesSupply { get; } = includesSupply;
        internal CancellationTokenSource Cancellation { get; } = new();
    }
}
