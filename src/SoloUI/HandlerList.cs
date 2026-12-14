namespace SoloUI;

/// <summary>
/// The framework's store for one event's handlers, used instead of a multicast delegate so that every handler's task is
/// observed and awaited in order.
/// </summary>
/// <typeparam name="TArgs">The type of the event arguments.</typeparam>
/// <remarks>
/// <para>
/// The list is a mutable struct kept in a field of the raising object and used only through that field. An event nobody
/// subscribes to costs one null reference. Adding or removing a handler copies the array, so raising never allocates
/// until a handler suspends, and a raise that is running keeps the handlers it started with: one removed meanwhile still
/// runs, one added meanwhile waits for the next raise.
/// </para>
/// <para>
/// A multicast delegate added as one handler is stored as its separate targets, so each target's task is awaited before
/// the next target runs, and removing the same multicast delegate removes its last contiguous occurrence, as delegate
/// removal does. Each handler's task is consumed exactly once, including tasks that completed synchronously.
/// </para>
/// <para>
/// Raising does not catch exceptions. A handler that throws synchronously throws out of <see cref="RaiseAsync"/>; one
/// that throws after an <see langword="await"/> faults the returned task. Either way later handlers do not run, and the
/// framework's event boundary reports the exception.
/// </para>
/// </remarks>
internal struct HandlerList<TArgs>
{
    private DelegateList<UIHandler<TArgs>> _handlers;

    public readonly bool IsEmpty => _handlers.Items is null;
    public void Add(UIHandler<TArgs>? handler) => _handlers.Add(handler);
    public void Remove(UIHandler<TArgs>? handler) => _handlers.Remove(handler);

    /// <summary>Runs every handler in order, each completing before the next starts.</summary>
    /// <param name="sender">The object raising the event.</param>
    /// <param name="args">The event arguments.</param>
    /// <returns>A task that completes when the last handler completes; already complete when no handler suspended.</returns>
    public readonly ValueTask RaiseAsync(object sender, TArgs args) =>
        RaiseCore(sender, args, owner: null, hook: null, continueOnSuspension: true, delivery: null);

    internal readonly ValueTask RaiseOwnedAsync(
        Control owner, TArgs args, UIHandler<TArgs>? hook, bool continueOnSuspension) =>
        RaiseCore(owner, args, owner, hook, continueOnSuspension, delivery: null);

    internal readonly ValueTask RaiseRoutedAsync(Control owner, TArgs args, DeliveryStamp delivery) =>
        RaiseCore(owner, args, owner, hook: null, continueOnSuspension: true, delivery);

    private readonly ValueTask RaiseCore(
        object sender, TArgs args, Control? owner, UIHandler<TArgs>? hook, bool continueOnSuspension, DeliveryStamp? delivery)
    {
        var handlers = _handlers.Items;
        if (hook is not null)
        {
            var pending = hook(sender, args);
            if (!pending.IsCompletedSuccessfully)
            {
                return continueOnSuspension && handlers is { Length: > 0 }
                    ? ContinueAsync(pending, handlers, 0, sender, args, owner, delivery)
                    : pending;
            }

            _ = pending.AsTask();
        }

        if (handlers is null)
        {
            return default;
        }

        for (var index = 0; index < handlers.Length && MayDeliver(owner, delivery); index++)
        {
            var pending = Invoke(handlers[index], sender, args, delivery);
            if (!pending.IsCompletedSuccessfully)
            {
                return continueOnSuspension && index + 1 < handlers.Length
                    ? ContinueAsync(pending, handlers, index + 1, sender, args, owner, delivery)
                    : pending;
            }

            _ = pending.AsTask();
        }

        return default;
    }

    private static bool MayDeliver(Control? owner, DeliveryStamp? delivery) =>
        owner is null || (owner.CanDeliverOwnedEvent && (delivery is not { } stamp || owner.IsAttachedForDelivery(stamp)));

    private static ValueTask Invoke(UIHandler<TArgs> handler, object sender, TArgs args, DeliveryStamp? delivery)
    {
        if (delivery is not { } stamp)
        {
            return handler(sender, args);
        }

        using var scope = stamp.Surface.Router.EnterExecution(stamp.Route);
        return handler(sender, args);
    }

    internal readonly void RaiseOwnedSynchronous(Control owner, TArgs args, UIHandler<TArgs>? hook)
    {
        var handlers = _handlers.Items;
        if (hook is not null)
        {
            SynchronousEvent.Consume(hook(owner, args));
        }

        for (var index = 0; handlers is not null && index < handlers.Length && owner.CanDeliverOwnedEvent; index++)
        {
            SynchronousEvent.Consume(handlers[index](owner, args));
        }
    }

    private static async ValueTask ContinueAsync(
        ValueTask pending, UIHandler<TArgs>[]? handlers, int next, object sender, TArgs args, Control? owner, DeliveryStamp? delivery)
    {
        await pending;
        for (var index = next; handlers is not null && index < handlers.Length && MayDeliver(owner, delivery); index++)
        {
            await Invoke(handlers[index], sender, args, delivery);
        }
    }
}

internal struct DelegateList<THandler> where THandler : Delegate
{
    private THandler[]? _handlers;

    internal readonly THandler[]? Items => _handlers;

    /// <summary>Adds <paramref name="handler"/>, or each target of a multicast delegate, at the end; null is ignored.</summary>
    /// <param name="handler">The handler to add. The same handler may be added more than once.</param>
    public void Add(THandler? handler)
    {
        // Edge case: adding null is a no-op, as for multicast delegates.
        if (handler is null)
        {
            return;
        }

        var targets = Targets(handler);
        var current = _handlers ?? [];
        var next = new THandler[current.Length + targets.Length];
        current.CopyTo(next, 0);
        targets.CopyTo(next, current.Length);
        _handlers = next;
    }

    /// <summary>
    /// Removes the last occurrence of <paramref name="handler"/>, or of a multicast delegate's targets in sequence; a handler
    /// not in the list, or null, is ignored.
    /// </summary>
    /// <param name="handler">The handler to remove.</param>
    public void Remove(THandler? handler)
    {
        var current = _handlers;
        if (handler is null || current is null)
        {
            return;
        }

        var targets = Targets(handler);
        var start = LastSequence(current, targets);
        if (start < 0)
        {
            return;
        }

        if (current.Length == targets.Length)
        {
            _handlers = null;
            return;
        }

        var next = new THandler[current.Length - targets.Length];
        Array.Copy(current, 0, next, 0, start);
        Array.Copy(current, start + targets.Length, next, start, current.Length - start - targets.Length);
        _handlers = next;
    }

    // A single-target delegate is its own target list; only multicast delegates allocate their invocation list.
    private static THandler[] Targets(THandler handler)
    {
        if (!handler.HasSingleTarget)
        {
            var invocations = handler.GetInvocationList();
            var targets = new THandler[invocations.Length];
            for (var index = 0; index < targets.Length; index++)
            {
                targets[index] = (THandler)invocations[index];
            }

            return targets;
        }

        return [handler];
    }

    private static int LastSequence(THandler[] handlers, THandler[] sequence)
    {
        for (var start = handlers.Length - sequence.Length; start >= 0; start--)
        {
            var matches = true;
            for (var offset = 0; offset < sequence.Length && matches; offset++)
            {
                matches = handlers[start + offset].Equals(sequence[offset]);
            }

            if (matches)
            {
                return start;
            }
        }

        return -1;
    }
}

internal static class SynchronousEvent
{
    internal static void Consume(ValueTask pending)
    {
        if (pending.IsCompleted)
        {
            pending.GetAwaiter().GetResult();
            return;
        }

        SetterEvents.Observe(pending);
        throw new InvalidOperationException("A synchronous UI event handler suspended.");
    }
}
