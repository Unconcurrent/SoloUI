namespace SoloUI;

/// <summary>Authors a current-state notification that coalesces changes during delivery.</summary>
/// <typeparam name="TArgs">The event argument type.</typeparam>
public sealed class ValueChangeEvent<TArgs>
{
    private readonly UIEvent<TArgs> _event;
    private ValueTuple<TArgs>? _latest;
    private bool _running;

    /// <summary>Creates a coalescing notification for a control.</summary>
    /// <param name="owner">The event sender and lifetime owner.</param>
    public ValueChangeEvent(Control owner) : this(owner, hook: null)
    {
    }

    /// <summary>Creates a coalescing notification with a protected hook.</summary>
    /// <param name="owner">The event sender and lifetime owner.</param>
    /// <param name="hook">A single method to run before public subscribers.</param>
    public ValueChangeEvent(Control owner, UIHandler<TArgs>? hook)
    {
        _event = new UIEvent<TArgs>(owner, hook);
        owner.RegisterOwnedEvent(ClearPending);
    }

    internal Control Owner => _event.Owner;

    /// <summary>Subscribes a handler to future deliveries.</summary>
    /// <param name="handler">The handler to subscribe.</param>
    public void Add(UIHandler<TArgs>? handler) => _event.Add(handler);

    /// <summary>Removes the last occurrence of a handler from future deliveries.</summary>
    /// <param name="handler">The handler to remove.</param>
    public void Remove(UIHandler<TArgs>? handler) => _event.Remove(handler);

    /// <summary>Starts delivery or schedules one more delivery with the latest arguments.</summary>
    /// <param name="args">The arguments, which must stay valid until they are delivered or superseded.</param>
    public void Raise(TArgs args)
    {
        Owner.VerifyPartOwnerAccess();
        Owner.Surface?.ReportValueChange(Owner);
        if (_running)
        {
            _latest = new ValueTuple<TArgs>(args);
            return;
        }

        if (!_event.HasListeners) { return; }
        SetterEvents.Raise(this, args, static (store, value) => store.Deliver(value));
    }

    private ValueTask Deliver(TArgs args)
    {
        _running = true;
        var suspended = false;
        var canSuspend = SetterEvents.CanObserveSuspension;
        try
        {
            do
            {
                ClearPending();
                var pending = _event.InvokeCore(args, canSuspend);
                if (!pending.IsCompletedSuccessfully)
                {
                    if (!canSuspend)
                    {
                        return pending;
                    }

                    suspended = true;
                    return ContinueAsync(pending);
                }

                _ = pending.AsTask();
                if (!TryTakeLatest(out var next))
                {
                    return default;
                }

                args = next;
            }
            while (true);
        }
        finally
        {
            if (!suspended)
            {
                Finish();
            }
        }
    }

    private async ValueTask ContinueAsync(ValueTask pending)
    {
        try
        {
            await pending;
            while (TryTakeLatest(out var args))
            {
                await _event.InvokeCore(args);
            }
        }
        finally
        {
            Finish();
        }
    }

    private bool TryTakeLatest([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TArgs args)
    {
        if (Owner.CanDeliverOwnedEvent && _latest is { } value)
        {
            args = value.Item1;
            ClearPending();
            return true;
        }

        args = default;
        return false;
    }

    private void ClearPending() => _latest = null;

    private void Finish()
    {
        ClearPending();
        _running = false;
    }
}
