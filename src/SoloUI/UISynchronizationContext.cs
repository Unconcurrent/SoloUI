namespace SoloUI;

/// <summary>
/// Runs <see langword="await"/> continuations of UI code as dispatcher posts on the UI thread, so code after an
/// <see langword="await"/> in a handler resumes on the UI thread.
/// </summary>
internal sealed class UISynchronizationContext : SynchronizationContext
{
    private readonly PostQueue _queue;
    private readonly int _uiThread;

    public UISynchronizationContext(PostQueue queue, int uiThread)
    {
        _queue = queue;
        _uiThread = uiThread;
    }

    /// <inheritdoc/>
    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        // An await already bound to an ended context cannot resume on the UI thread.
        _queue.TryPost(new PostedWork(d, state));
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Called from another thread, which would block it on the UI thread.</exception>
    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (Environment.CurrentManagedThreadId != _uiThread)
        {
            throw new InvalidOperationException("Waiting for the UI thread from another thread is not supported; use Post.");
        }

        d(state);
    }

    /// <inheritdoc/>
    public override SynchronizationContext CreateCopy() => this;
}
