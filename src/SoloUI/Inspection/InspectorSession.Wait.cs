namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    /// <summary>Waits for a state predicate using UI virtual/real time and a bounded timeout.</summary>
    /// <param name="target">The target, which is revalidated on every observation.</param>
    /// <param name="condition">The expected state condition.</param>
    /// <param name="timeout">The positive maximum duration.</param>
    /// <param name="cancellationToken">Cancels the pending wait.</param>
    /// <returns>The matching state or a typed timeout containing the last observed state summary.</returns>
    public async ValueTask<Result<InspectorState, InspectorException>> WaitAsync(InspectorTarget target,
        Func<InspectorState, bool> condition, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Verify();
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        var initial = Inspect(target);
        if (!initial.IsSuccess || condition(initial.Value)) { return initial; }
        var completion = new TaskCompletionSource<Result<InspectorState, InspectorException>>();
        var clock = _application.Time;
        long start = clock.GetTimestamp();
        var owner = target.Control.Surface?.Host;
        if (owner is null) { return new(Failure("StaleTarget", "Surface retired.")); }
        var timer = new UITimer(owner.Root.Root) { Interval = TimeSpan.FromMilliseconds(Math.Min(10, timeout.TotalMilliseconds)) };
        var retirement = owner.ShowingLifetime.Register(() => Finish(new(Failure("StaleTarget", "The showing retired."))));
        timer.Tick += (_, _) =>
        {
            if (_disposed) { Finish(new(Failure("StaleTarget", "The inspector session retired."))); }
            else if (cancellationToken.IsCancellationRequested) { Finish(new(Failure("Cancelled", "The wait was cancelled."))); }
            else
            {
                var current = Inspect(target);
                if (!current.IsSuccess || condition(current.Value)) { Finish(current); }
                else if (clock.GetElapsedTime(start) >= timeout)
                {
                    var state = current.Value;
                    Finish(new(Failure("Timeout", $"{state.Name}: frame {state.PresentedFrame}, " +
                        $"visible {state.Visible}, enabled {state.Enabled}, focus {state.Focused}, selected {state.SelectedCount}.")));
                }
            }
            return default;
        };
        timer.Start();
        try { return await completion.Task; }
        finally
        {
            timer.Stop();
            timer.Owner.ReleaseTimer(timer);
            await retirement.DisposeAsync();
        }

        void Finish(Result<InspectorState, InspectorException> result)
        {
            timer.Stop();
            completion.TrySetResult(result);
        }

    }

    /// <summary>Waits for a successful presentation newer than the caller's observed frame.</summary>
    /// <param name="target">A stable control reference.</param>
    /// <param name="after">The previous presentation version.</param>
    /// <param name="timeout">The maximum duration.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The state carrying the later frame version, or typed failure.</returns>
    public ValueTask<Result<InspectorState, InspectorException>> WaitForFrameAsync(InspectorTarget target, ulong after,
        TimeSpan timeout, CancellationToken cancellationToken = default) =>
        WaitAsync(target, state => state.PresentedFrame > after, timeout, cancellationToken);
}
