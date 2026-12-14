using System.Runtime.ExceptionServices;

namespace SoloUI;

/// <summary>
/// The single place where the framework runs application code as a turn and catches what it throws, so every handler's
/// task is observed and every failure reaches the application's unhandled-exception handling.
/// </summary>
/// <remarks>
/// <para>
/// A turn that completes synchronously costs nothing extra. A turn that suspends is observed until it completes; its
/// failure is reported then, as its own turn. Exceptions are reported to a handler that decides whether the application
/// handled them; an unhandled one is kept and rethrown by <see cref="ThrowIfFailed"/> when the loop returns.
/// </para>
/// <para>
/// Catching every exception type here is deliberate: this is the event boundary of section 26.
/// </para>
/// </remarks>
internal sealed class EventBoundary
{
    private readonly Func<Exception, ValueTask<bool>> _report;
    private ExceptionDispatchInfo? _failure;
    private int _suspendedTurns;

    /// <summary>
    /// Creates a boundary that passes each exception to <paramref name="report"/>, whose task tells whether the application
    /// handled it; a suspended report decides when it completes.
    /// </summary>
    public EventBoundary(Func<Exception, ValueTask<bool>> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        _report = report;
    }

    /// <summary>Gets whether an unhandled exception ended the application.</summary>
    public bool HasFailed => _failure is not null;

    /// <summary>Gets the number of turns that suspended and have not completed yet.</summary>
    public int SuspendedTurns => _suspendedTurns;

    /// <summary>Runs posted work as one turn.</summary>
    public void Run(in PostedWork work)
    {
        ValueTask pending;
        try
        {
            pending = work.Run();
        }
        catch (Exception exception)
        {
            Report(exception);
            return;
        }

        Observe(pending);
    }

    /// <summary>Observes a task produced by framework-raised application code, such as an event raised by a setter.</summary>
    public void Observe(ValueTask pending)
    {
        if (pending.IsCompletedSuccessfully)
        {
            // Consumed once, so a pooled task source returns to its owner; nothing is allocated.
            _ = pending.AsTask();
            return;
        }

        _suspendedTurns++;
        _ = ObserveAsync(pending);
    }

    /// <summary>
    /// Reports an exception that application code threw synchronously where the framework called it directly, such as a
    /// control's paint during a frame or a routed input handler.
    /// </summary>
    public void ReportCaught(Exception exception) => Report(exception);

    /// <summary>Rethrows the first unhandled exception, with its original stack, if one ended the application.</summary>
    public void ThrowIfFailed() => _failure?.Throw();

    internal Exception? TakeFailure()
    {
        var failure = _failure;
        _failure = null;
        return failure?.SourceException;
    }

    private async Task ObserveAsync(ValueTask pending)
    {
        try
        {
            await pending;
        }
        catch (Exception exception)
        {
            Report(exception);
        }
        finally
        {
            _suspendedTurns--;
        }
    }

    private void Report(Exception exception)
    {
        ValueTask<bool> decision;
        try
        {
            decision = _report(exception);
        }
        catch (Exception reportFailure)
        {
            // Edge case: the unhandled-exception handler itself threw; both failures end the application.
            Fail(new AggregateException(exception, reportFailure));
            return;
        }

        if (decision.IsCompletedSuccessfully)
        {
            if (!decision.Result)
            {
                Fail(exception);
            }

            return;
        }

        _suspendedTurns++;
        _ = DecideLaterAsync(decision, exception);
    }

    private async Task DecideLaterAsync(ValueTask<bool> decision, Exception exception)
    {
        try
        {
            if (!await decision)
            {
                Fail(exception);
            }
        }
        catch (Exception reportFailure)
        {
            Fail(new AggregateException(exception, reportFailure));
        }
        finally
        {
            _suspendedTurns--;
        }
    }

    private void Fail(Exception exception) => _failure ??= ExceptionDispatchInfo.Capture(exception);
}
