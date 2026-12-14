using System.Collections.Concurrent;

namespace SoloUI.Audio;

// One on-demand owner for native routes that must finish on the same thread on which they opened.
internal sealed class AudioOutputLoop : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

    internal static Task RunAsync(Func<Task> pump, Action<Exception> fault) =>
        Task.Factory.StartNew(() =>
        {
            using var loop = new AudioOutputLoop();
            return loop.Run(pump, fault);
        }, CancellationToken.None, TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default)
            .Unwrap();

    public override void Post(SendOrPostCallback callback, object? state) => _queue.Add((callback, state));

    private Task Run(Func<Task> pump, Action<Exception> fault)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            var completion = FinishAsync(pump, fault);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable()) { callback(state); }
            return completion;
        }
        finally { SetSynchronizationContext(previous); }
    }

    public void Dispose() => _queue.Dispose();

    private async Task FinishAsync(Func<Task> pump, Action<Exception> fault)
    {
        try { await pump(); }
        catch (Exception error) { fault(error); }
        finally { _queue.CompleteAdding(); }
    }
}
