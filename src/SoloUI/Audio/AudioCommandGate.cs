namespace SoloUI.Audio;

// Admission is serialized on the owner, but cancellation can arrive from a caller on another thread.
internal sealed class AudioCommandGate
{
    private readonly Lock _sync = new();
    private readonly LinkedList<Waiter> _waiting = new();
    private bool _held;

    internal async ValueTask WaitAsync(CancellationToken token)
    {
        TaskCompletionSource completion;
        Waiter waiter;
        lock (_sync)
        {
            token.ThrowIfCancellationRequested();
            if (!_held)
            {
                _held = true;
                return;
            }
            completion = new TaskCompletionSource();
            waiter = new Waiter(this, completion, token);
            waiter.Node = _waiting.AddLast(waiter);
        }

        var registration = token.UnsafeRegister(static state =>
        {
            if (state is Waiter pending) { pending.Cancel(); }
        }, waiter);
        try
        {
            await completion.Task;
            // Success starts the next command on a new turn. Cancellation can settle immediately.
            await Task.Yield();
        }
        finally { _ = registration.Unregister(); }
    }

    internal void Release()
    {
        Waiter next;
        lock (_sync)
        {
            if (_waiting.First is not { } node)
            {
                _held = false;
                return;
            }
            next = node.Value;
            _waiting.RemoveFirst();
            next.Node = null;
        }
        next.Completion.SetResult();
    }

    private void Cancel(Waiter waiter)
    {
        lock (_sync)
        {
            if (waiter.Node is not { } node) { return; }
            _waiting.Remove(node);
            waiter.Node = null;
        }
        waiter.Completion.SetCanceled(waiter.Token);
    }

    private sealed class Waiter(AudioCommandGate gate, TaskCompletionSource completion, CancellationToken token)
    {
        internal CancellationToken Token { get; } = token;
        internal TaskCompletionSource Completion { get; } = completion;
        internal LinkedListNode<Waiter>? Node { get; set; }
        internal void Cancel() => gate.Cancel(this);
    }
}
