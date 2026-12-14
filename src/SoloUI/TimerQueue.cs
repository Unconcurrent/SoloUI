namespace SoloUI;

/// <summary>The running timers and one-shot deadlines of one application on the UI thread.</summary>
/// <remarks>
/// A min-heap keyed by platform timestamps with lazy deletion: stopping or rescheduling a timer changes its generation, and
/// entries of an older generation are dropped when they reach the top. Steady ticking allocates nothing once the heap's
/// storage has grown.
/// </remarks>
internal sealed class TimerQueue
{
    private readonly PriorityQueue<TimerEntry, long> _heap = new();

    /// <summary>Gets the earliest live deadline, or <see cref="long.MaxValue"/> when no timer runs.</summary>
    public long NextDeadline
    {
        get
        {
            DropStale();
            return _heap.TryPeek(out _, out var deadline) ? deadline : long.MaxValue;
        }
    }

    /// <summary>Queues <paramref name="timer"/> to fire at <paramref name="deadline"/> under its current generation.</summary>
    public void Schedule(UITimer timer, long deadline) => _heap.Enqueue(new TimerEntry(timer, timer.Generation), deadline);

    internal Deadline Schedule(Func<ValueTask> callback, long deadline)
    {
        var work = new Deadline(callback);
        _heap.Enqueue(new TimerEntry(work, 0), deadline);
        return work;
    }

    /// <summary>Fires every timer whose deadline is at or before <paramref name="now"/>, earliest first.</summary>
    /// <remarks>A timer rescheduled by its own tick for a time still due waits for the next pass, so a pass always ends.</remarks>
    public void FireDue(long now, EventBoundary boundary, Application? hosted = null)
    {
        var count = _heap.Count;
        while (count-- > 0 && hosted?.HostedDispatchStopped != true &&
            _heap.TryPeek(out var entry, out var deadline) && deadline <= now)
        {
            _heap.Dequeue();
            entry.Fire(deadline, now, boundary);
        }
    }

    private void DropStale()
    {
        while (_heap.TryPeek(out var entry, out _) && !entry.IsLive)
        {
            _heap.Dequeue();
        }
    }

    private readonly record struct TimerEntry(object Owner, int Generation)
    {
        internal bool IsLive => Owner is UITimer timer ? IsCurrent(timer) : Owner is Deadline { IsPending: true };

        internal void Fire(long deadline, long now, EventBoundary boundary)
        {
            if (Owner is UITimer timer && IsCurrent(timer)) { timer.Fire(deadline, now, boundary); }
            else if (Owner is Deadline work) { work.Fire(boundary); }
        }

        private bool IsCurrent(UITimer timer) => timer.Generation == Generation && timer.IsRunning;
    }

    internal sealed class Deadline(Func<ValueTask> callback)
    {
        private Func<ValueTask>? _callback = callback;

        internal bool IsPending => _callback is not null;

        internal void Cancel() => _callback = null;

        internal void Fire(EventBoundary boundary)
        {
            if (_callback is not { } due) { return; }
            _callback = null;
            boundary.Run(new PostedWork(due));
        }
    }
}
