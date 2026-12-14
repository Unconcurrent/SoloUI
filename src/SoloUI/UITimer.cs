namespace SoloUI;

/// <summary>A timer that raises <see cref="Tick"/> on the UI thread, owned by a control.</summary>
/// <remarks>
/// <para>
/// A timer runs only while its owner is attached to a window of the running application. Detaching the owner stops the
/// timer, and reattaching does not restart it.
/// </para>
/// <para>
/// A <see cref="Tick"/> handler never runs twice at once. Ticks that fall due while a handler is pending are skipped, not
/// queued, and missed intervals are not replayed, so a slow handler causes no burst afterwards.
/// </para>
/// </remarks>
public sealed class UITimer
{
    private readonly Func<ValueTask> _raiseTick;
    private HandlerList<EventArgs> _tick;
    private TimeSpan _interval = TimeSpan.FromMilliseconds(100);
    private Application? _application;
    private bool _tickPending;

    /// <summary>Creates a stopped timer owned by <paramref name="owner"/>, with an interval of 100 milliseconds.</summary>
    /// <param name="owner">The control whose attachment the timer follows; a window may own timers too.</param>
    public UITimer(Control owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Owner = owner;
        _raiseTick = RaiseTick;
        owner.AdoptTimer(this);
    }

    /// <summary>Occurs each time the interval elapses while the timer runs.</summary>
    public event UIHandler<EventArgs>? Tick
    {
        add => _tick.Add(value);
        remove => _tick.Remove(value);
    }

    /// <summary>Gets the control that owns the timer.</summary>
    public Control Owner { get; }

    /// <summary>Gets or sets the time between ticks. Changing it while running restarts the wait from now.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to zero, a negative value or <see cref="Timeout.InfiniteTimeSpan"/>.</exception>
    public TimeSpan Interval
    {
        get => _interval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            if (value == _interval)
            {
                return;
            }

            _interval = value;
            if (IsRunning && _application is { } application)
            {
                Generation++;
                application.Timers.Schedule(this, application.Timestamp + IntervalTicks(application));
            }
        }
    }

    /// <summary>Gets whether the timer is running.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Gets the generation the timer queue compares its entries with.</summary>
    internal int Generation { get; private set; }

    /// <summary>Starts the timer; the first tick comes one interval from now. Starting a running timer does nothing.</summary>
    /// <exception cref="InvalidOperationException">The owner is not attached to a window, or no application is running.</exception>
    /// <exception cref="ObjectDisposedException">The owner is disposed or being disposed.</exception>
    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        ObjectDisposedException.ThrowIf(Owner.IsDisposingOrDisposed, Owner);
        if (Owner.Window is null)
        {
            throw new InvalidOperationException("A timer runs only while its owner is attached to a window.");
        }

        var application = Application.Current
            ?? throw new InvalidOperationException("A timer runs only while an application is running.");
        _application = application;
        IsRunning = true;
        Generation++;
        application.Timers.Schedule(this, application.Timestamp + IntervalTicks(application));
    }

    /// <summary>Stops the timer. A pending <see cref="Tick"/> handler finishes; no further tick comes.</summary>
    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        Generation++;
    }

    /// <summary>Raises the tick due at <paramref name="deadline"/> and schedules the next one after <paramref name="now"/>.</summary>
    internal void Fire(long deadline, long now, EventBoundary boundary)
    {
        if (_application is not { } application)
        {
            return;
        }

        // Edge case: missed intervals, from a slow pass or a pending handler, are skipped rather than replayed.
        var interval = IntervalTicks(application);
        var next = deadline + interval;
        if (next <= now)
        {
            next += ((now - next) / interval + 1) * interval;
        }

        application.Timers.Schedule(this, next);
        if (!_tickPending)
        {
            boundary.Run(new PostedWork(_raiseTick));
        }
    }

    private long IntervalTicks(Application application) =>
        Math.Max(1, (long)(_interval.TotalSeconds * application.Time.TimestampFrequency));

    // A tick whose handlers all complete synchronously allocates nothing in any build: the raise is consumed at once, and an
    // async continuation, which a Debug build would allocate, is used only once a handler suspends. The tick stays pending
    // for the whole raise, so overlapping intervals are skipped.
    private ValueTask RaiseTick()
    {
        _tickPending = true;
        var handedOver = false;
        try
        {
            var pending = _tick.RaiseAsync(Owner, EventArgs.Empty);
            if (!pending.IsCompletedSuccessfully)
            {
                handedOver = true;
                return TrackTickAsync(pending);
            }

            _ = pending.AsTask();
            return default;
        }
        finally
        {
            if (!handedOver)
            {
                _tickPending = false;
            }
        }
    }

    private async ValueTask TrackTickAsync(ValueTask pending)
    {
        try
        {
            await pending;
        }
        finally
        {
            _tickPending = false;
        }
    }
}
