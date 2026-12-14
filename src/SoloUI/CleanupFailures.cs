using System.Runtime.ExceptionServices;

namespace SoloUI;

/// <summary>
/// The exceptions thrown while the framework finishes owed cleanup, such as attach and detach callbacks or the disposal of
/// a subtree, kept in occurrence order so none is lost.
/// </summary>
/// <remarks>
/// The cleanup guarantee of section 26: every owed step runs, then exactly one failure is rethrown unchanged, with its
/// original stack, and several are rethrown together as an <see cref="AggregateException"/> in the order they occurred,
/// as <c>CancellationTokenSource.Cancel</c> does. Nothing is allocated unless a step throws.
/// </remarks>
internal struct CleanupFailures
{
    private ExceptionDispatchInfo? _first;
    private List<Exception>? _all;

    /// <summary>Gets whether any step failed.</summary>
    public readonly bool HasFailures => _first is not null;

    /// <summary>Gets whether more than one failure was recorded.</summary>
    public readonly bool HasSeveral => _all is not null;

    /// <summary>Records <paramref name="exception"/> after the ones already recorded.</summary>
    public void Add(Exception exception)
    {
        if (_first is null)
        {
            _first = ExceptionDispatchInfo.Capture(exception);
            return;
        }

        (_all ??= [_first.SourceException]).Add(exception);
    }

    /// <summary>Records every failure of <paramref name="other"/>, in its order, after the ones already recorded.</summary>
    public void Add(in CleanupFailures other)
    {
        if (other._all is { } all)
        {
            foreach (var exception in all)
            {
                Add(exception);
            }
        }
        else if (other._first is { } first)
        {
            Add(first.SourceException);
        }
    }

    // An ended dispatcher cannot deliver another cleanup turn. Observe only the result already available.
    internal void AddSettled(Task? task)
    {
        if (task is not { IsCompleted: true }) { return; }
        if (task.Exception is { } fault)
        {
            foreach (var error in fault.InnerExceptions) { Add(error); }
        }
        else if (task.IsCanceled)
        {
            Capture(new ValueTask(task), static canceled => SynchronousEvent.Consume(canceled));
        }
    }

    // Use only for individual owed cleanup steps, never to change an operation's ordinary failure policy.
    internal void Capture<T>(T target, Action<T> cleanup)
    {
        try
        {
            cleanup(target);
        }
        catch (Exception failure)
        {
            Add(failure);
        }
    }

    /// <summary>Rethrows the recorded failures: the single one unchanged, or all of them as one aggregate.</summary>
    public readonly void ThrowIfAny()
    {
        if (_all is { } all)
        {
            throw new AggregateException(all);
        }

        _first?.Throw();
    }

    internal readonly void Settle(TaskCompletionSource complete)
    {
        if (_all is { } all) { complete.SetException(new AggregateException(all)); }
        else if (_first is { } first) { complete.SetException(first.SourceException); }
        else { complete.SetResult(); }
    }
}
