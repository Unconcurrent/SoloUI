namespace SoloUI;

/// <summary>Runs work on the UI thread. <see cref="Post(Action)"/> is the only member any thread may call.</summary>
/// <remarks>
/// Work posted before a loop pass starts runs in that pass, in order; work posted while it runs waits for the next pass.
/// Exceptions from posted work go to <c>Application.UnhandledException</c>.
/// </remarks>
public sealed class Dispatcher
{
    private readonly PostQueue _posts;
    private int _uiThread = -1;

    internal Dispatcher(PostQueue posts) => _posts = posts;

    /// <summary>Queues <paramref name="action"/> to run on the UI thread. Callable from any thread.</summary>
    /// <param name="action">The work to run.</param>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        PostCore(new PostedWork(action));
    }

    /// <summary>Queues <paramref name="work"/> to run on the UI thread; its task is observed. Callable from any thread.</summary>
    /// <param name="work">The work to run.</param>
    public void Post(Func<ValueTask> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        PostCore(new PostedWork(work));
    }

    private void PostCore(in PostedWork work)
    {
        if (!_posts.TryPost(work))
        {
            throw new InvalidOperationException("The application dispatcher has ended.");
        }
    }

    /// <summary>Returns whether the caller runs on the UI thread, where controls may be used.</summary>
    /// <returns><see langword="true"/> on the thread running <c>Application.Run</c>.</returns>
    public bool CheckAccess() => Environment.CurrentManagedThreadId == Volatile.Read(ref _uiThread);

    /// <summary>Records the UI thread when the application starts running, or none when it stops.</summary>
    internal void SetUIThread(int thread) => Volatile.Write(ref _uiThread, thread);
}
