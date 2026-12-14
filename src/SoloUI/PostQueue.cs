namespace SoloUI;

/// <summary>
/// The dispatcher's queue of work posted for the UI thread. Posting is thread-safe and wakes the platform; running happens
/// only on the UI thread.
/// </summary>
/// <remarks>
/// A pass runs exactly the posts queued before it started; posts added while it runs wait for the next pass, so a post that
/// re-posts itself cannot starve input and frames. Two lists are swapped under the lock, so steady posting from the UI
/// thread allocates nothing once the lists have grown.
/// </remarks>
internal sealed class PostQueue
{
    private readonly Lock _gate = new();
    private readonly Action _wake;
    private List<PostedWork> _incoming = new(16);
    private List<PostedWork> _running = new(16);
    private bool _stopped;

    /// <summary>Creates a queue that calls <paramref name="wake"/>, which must be thread-safe, after each post.</summary>
    public PostQueue(Action wake)
    {
        ArgumentNullException.ThrowIfNull(wake);
        _wake = wake;
    }

    /// <summary>Gets whether any post is waiting.</summary>
    public bool HasPending
    {
        get
        {
            lock (_gate)
            {
                return _incoming.Count > 0;
            }
        }
    }

    /// <summary>Queues an internal notification while the context can still deliver it.</summary>
    public void Post(in PostedWork work) => TryPost(work);

    /// <summary>Queues <paramref name="work"/> from any thread if the context still accepts work.</summary>
    public bool TryPost(in PostedWork work)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return false;
            }

            _incoming.Add(work);
            _wake();
            return true;
        }
    }

    /// <summary>Ends the context and drops continuations queued to it.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            _incoming.Clear();
            _running.Clear();
        }
    }

    /// <summary>Takes the posts queued so far, in order, for one pass. Call only on the UI thread.</summary>
    /// <returns>The posts to run; valid until the next call.</returns>
    public List<PostedWork> TakeBatch()
    {
        lock (_gate)
        {
            _running.Clear();
            (_incoming, _running) = (_running, _incoming);
        }

        return _running;
    }
}

/// <summary>One posted piece of work: an action, a function returning a task, or a synchronization-context callback.</summary>
internal readonly struct PostedWork
{
    private readonly Action? _action;
    private readonly Func<ValueTask>? _function;
    private readonly SendOrPostCallback? _callback;
    private readonly object? _state;

    public PostedWork(Action action) => _action = action;

    public PostedWork(Func<ValueTask> function) => _function = function;

    public PostedWork(SendOrPostCallback callback, object? state)
    {
        _callback = callback;
        _state = state;
    }

    /// <summary>Runs the work and returns its task, already complete for actions and callbacks.</summary>
    public ValueTask Run()
    {
        if (_function is not null)
        {
            return _function();
        }

        if (_action is not null)
        {
            _action();
        }
        else
        {
            _callback?.Invoke(_state);
        }

        return default;
    }
}
