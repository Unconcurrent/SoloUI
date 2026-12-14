namespace SoloUI.Audio;

internal static class AudioCodecWork
{
    internal static ValueTask<T> RunAsync<T>(Func<T> work, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (OperatingSystem.IsBrowser()) { return new(work()); }
        return Native.RunAsync(work, token);
    }

    // Each admitted player has one producer, which parks asynchronously at the ring's space limit.
    internal static Task RunPlaybackAsync(Func<Task> fill) => Task.Run(fill);

    private static class Native
    {
        private const int _activeLimit = 2;
        private const int _admittedLimit = 8;
        private static readonly SemaphoreSlim _slots = new(_activeLimit);
        private static int _admitted;

        // A blocked vendor call must leave the playback pool available even on a one-processor runtime.
        internal static async ValueTask<T> RunAsync<T>(Func<T> work, CancellationToken token)
        {
            if (Interlocked.Increment(ref _admitted) > _admittedLimit)
            {
                Interlocked.Decrement(ref _admitted);
                throw new AudioUnavailableException("The compressed audio work capacity is in use.");
            }
            try
            {
                await _slots.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    return await Task.Factory.StartNew(work, token,
                        TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default).ConfigureAwait(false);
                }
                finally { _slots.Release(); }
            }
            finally { Interlocked.Decrement(ref _admitted); }
        }
    }
}
