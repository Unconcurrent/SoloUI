namespace SoloUI.Platform;

// Engine requests that need an answer. Each one is settled exactly once: by its answer or, at retirement, as cancelled.
internal sealed class WebViewPendingRequests
{
    private readonly Dictionary<long, Action> _cancel = [];
    private long _next;

    internal bool IsRetired { get; private set; }

    internal int Count => _cancel.Count;

    // A request added after retirement is cancelled at once and gets no token.
    internal long Add(Action cancel)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        if (IsRetired)
        {
            cancel();
            return 0;
        }
        long token = ++_next;
        _cancel.Add(token, cancel);
        return token;
    }

    // True once for a live token. The caller then gives the engine its answer.
    internal bool TryTake(long token) => _cancel.Remove(token);

    internal void CancelAll()
    {
        IsRetired = true;
        var failures = default(CleanupFailures);
        while (_cancel.Count != 0)
        {
            using var entries = _cancel.GetEnumerator();
            entries.MoveNext();
            var (token, cancel) = entries.Current;
            _cancel.Remove(token);
            failures.Capture(cancel, static action => action());
        }
        failures.ThrowIfAny();
    }
}
