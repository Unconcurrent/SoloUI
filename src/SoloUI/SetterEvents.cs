namespace SoloUI;

/// <summary>
/// The one policy every control uses for an event raised by a property setter (section 6): its handlers start at once and
/// the setter does not wait for them. Every failure of a raise accepted while the application runs, or kept for its coming
/// run, is observed by the framework.
/// </summary>
/// <remarks>
/// <para>
/// While the application runs, a failure, synchronous or after an await, goes to <c>Application.UnhandledException</c> and
/// the setter never throws it. While an application exists but has not started running, as while a window is built, a
/// synchronous failure reaches the setter's caller and a handler that suspends is kept and observed once the run starts.
/// </para>
/// <para>
/// With no application, or after its run ended, nothing could observe a handler that suspends, so the setter's caller gets
/// <see cref="InvalidOperationException"/>; that rejected raise's task is still consumed once, and its later outcome is
/// left to the .NET unobserved task mechanism, the one exception to framework observation. A synchronous failure reaches
/// the caller as it is.
/// </para>
/// <para>
/// A control raises a setter event with <see cref="Raise{TOwner}"/>, passing itself and a static lambda that runs its
/// protected hook and then its handlers, which allocates nothing when no handler suspends.
/// </para>
/// </remarks>
internal static class SetterEvents
{
    /// <summary>Raises a setter event: starts <paramref name="raise"/> at once and applies the section 6 policy to it.</summary>
    /// <typeparam name="TOwner">The control raising the event.</typeparam>
    /// <param name="owner">The control, passed to <paramref name="raise"/> so the lambda captures nothing.</param>
    /// <param name="raise">Runs the protected hook, then the public handlers, and returns the raise's task.</param>
    /// <exception cref="InvalidOperationException">A handler suspended and no running or future run can observe it.</exception>
    public static void Raise<TOwner>(TOwner owner, Func<TOwner, ValueTask> raise)
        where TOwner : class => Raise(owner, raise, static (target, callback) => callback(target));

    internal static void Raise<TOwner, TState>(TOwner owner, TState state, Func<TOwner, TState, ValueTask> raise)
        where TOwner : class
    {
        ValueTask pending;
        using var scope = Enter();
        try
        {
            pending = raise(owner, state);
        }
        catch (Exception exception)
        {
            if (!Report(exception))
            {
                throw;
            }

            return;
        }

        Observe(pending);
    }

    internal static bool CanObserveSuspension => Application.Current is not null || Application.NotYetRunning is not null;

    /// <summary>
    /// Starts a setter raise: before the run, under the application's UI context, so a handler resuming after an await
    /// continues on the UI thread once the run starts, never on whichever thread completed what it awaited.
    /// </summary>
    /// <returns>A scope restoring the thread's context when disposed.</returns>
    public static RaiseScope Enter()
    {
        if (Application.Current is not null || Application.NotYetRunning is not { } building)
        {
            return default;
        }

        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(building.BuildingContext);
        return new RaiseScope(previous, restores: true);
    }

    /// <summary>Takes a synchronous failure of a setter-raised event while the application runs.</summary>
    /// <param name="exception">What the hook or a handler threw before returning.</param>
    /// <returns>True when it was reported; false when the caller must rethrow it to the setter's caller.</returns>
    public static bool Report(Exception exception)
    {
        if (Application.Current is not { } application)
        {
            return false;
        }

        application.Boundary.ReportCaught(exception);
        return true;
    }

    /// <summary>Observes the task a setter-raised event returned.</summary>
    /// <param name="pending">The raise's task.</param>
    /// <exception cref="InvalidOperationException">A handler suspended and no running or future run can observe it.</exception>
    public static void Observe(ValueTask pending)
    {
        if (pending.IsCompletedSuccessfully)
        {
            // Consumed once, so a pooled task source returns to its owner; nothing is allocated.
            _ = pending.AsTask();
            return;
        }

        if (Application.Current is { } running)
        {
            running.Boundary.Observe(pending);
            return;
        }

        if (pending.IsCompleted)
        {
            // Edge case: it failed without suspending and nothing runs to report it, so the caller gets the failure.
            pending.GetAwaiter().GetResult();
            return;
        }

        if (Application.NotYetRunning is { } building)
        {
            building.KeepUntilRun(pending);
            return;
        }

        // Edge case: nothing can observe it. The task is still consumed exactly once, as a Task the caller cannot reach,
        // and the caller learns that its outcome will go unobserved.
        _ = pending.AsTask();
        throw new InvalidOperationException(
            "An event handler suspended while no application was running to observe it; raise such events while it runs.");
    }
}

/// <summary>Restores the thread's synchronization context after a setter raise started before the run.</summary>
internal readonly struct RaiseScope : IDisposable
{
    private readonly SynchronizationContext? _previous;
    private readonly bool _restores;

    /// <summary>Creates a scope that restores <paramref name="previous"/> when <paramref name="restores"/> is true.</summary>
    public RaiseScope(SynchronizationContext? previous, bool restores)
    {
        _previous = previous;
        _restores = restores;
    }

    /// <summary>Restores the context the thread had before the raise.</summary>
    public void Dispose()
    {
        if (_restores)
        {
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }
}
