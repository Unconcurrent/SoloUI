namespace SoloUI;

/// <summary>Authors an ordered, owner-bound UI event for a control.</summary>
/// <typeparam name="TArgs">The event argument type.</typeparam>
public sealed class UIEvent<TArgs>
{
    private HandlerList<TArgs> _handlers;
    private UIHandler<TArgs>? _hook;

    /// <summary>Creates an event store that the owner's terminal cleanup releases.</summary>
    /// <param name="owner">The event sender and lifetime owner.</param>
    public UIEvent(Control owner) : this(owner, hook: null)
    {
    }

    /// <summary>Creates an event store with a hook that runs before its public subscribers.</summary>
    /// <param name="owner">The event sender and lifetime owner.</param>
    /// <param name="hook">A single method, or null when the event has no hook.</param>
    public UIEvent(Control owner, UIHandler<TArgs>? hook)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (hook is not null && !hook.HasSingleTarget)
        {
            throw new ArgumentException("An event hook must be a single method.", nameof(hook));
        }

        Owner = owner;
        _hook = hook;
        owner.RegisterOwnedEvent(Release);
    }

    internal Control Owner { get; }
    internal bool HasListeners => _hook is not null || !_handlers.IsEmpty;

    /// <summary>Subscribes a handler. Each target of a multicast handler completes before the next starts.</summary>
    /// <param name="handler">The handler to subscribe.</param>
    public void Add(UIHandler<TArgs>? handler)
    {
        Owner.VerifyPartOwnerAccess();
        _handlers.Add(handler);
    }

    /// <summary>Removes the last occurrence of a handler from future invocations.</summary>
    /// <param name="handler">The handler to remove.</param>
    public void Remove(UIHandler<TArgs>? handler)
    {
        Owner.VerifyOwnerThread();
        _handlers.Remove(handler);
    }

    /// <summary>Delivers the event. The caller consumes the returned task once.</summary>
    /// <param name="args">The event arguments.</param>
    /// <returns>The complete ordered delivery.</returns>
    public ValueTask InvokeAsync(TArgs args)
    {
        Owner.VerifyPartOwnerAccess();
        return InvokeCore(args);
    }

    /// <summary>Delivers a synchronous event, such as a frame callback that borrows a canvas.</summary>
    /// <param name="args">Arguments valid during this call.</param>
    /// <exception cref="InvalidOperationException">A handler suspended. Later handlers are not started.</exception>
    public void InvokeSynchronous(TArgs args)
    {
        Owner.VerifyPartOwnerAccess();
        _handlers.RaiseOwnedSynchronous(Owner, args, _hook);
    }

    /// <summary>Starts a setter notification and gives its observation to the application setter policy.</summary>
    /// <param name="args">The event arguments.</param>
    public void Raise(TArgs args)
    {
        Owner.VerifyPartOwnerAccess();
        SetterEvents.Raise(this, args, static (store, value) => store.InvokeCore(value, SetterEvents.CanObserveSuspension));
    }

    internal ValueTask InvokeCore(TArgs args, bool continueOnSuspension = true) =>
        _handlers.RaiseOwnedAsync(Owner, args, _hook, continueOnSuspension);

    private void Release()
    {
        _handlers = default;
        _hook = null;
    }
}
