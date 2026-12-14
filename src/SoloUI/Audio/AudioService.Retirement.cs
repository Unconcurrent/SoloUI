using SoloUI.Platform;

namespace SoloUI.Audio;

public sealed partial class AudioService
{
    private static readonly TimeSpan _nativeCloseGrace = TimeSpan.FromMilliseconds(250);
    private AudioOutputOwner? _outputOwner;
    private AudioOutputOwner? _detachedCloser;

    private void StartOutputOwner(IAudioOutputProvider provider, TaskCompletionSource opening, bool replacement = false,
        AudioOverloadProtection? protection = null)
    {
        var owner = new AudioOutputOwner(provider, opening, protection ?? new AudioOverloadProtection());
        _outputOwner = owner;
        if (owner.Background)
        {
            _backgroundOutput = AudioOutputLoop.RunAsync(() => PumpAsync(owner, replacement),
                error => OutputFaulted(owner, error));
        }
        else { _ = PumpAsync(owner, replacement); }
    }

    private TaskCompletionSource WatchOutputClose(AudioOutputOwner owner, Exception? failure, long confirmed, bool replacement)
    {
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = ObserveOutputCloseAsync(owner, closing.Task, failure, confirmed, replacement);
        return closing;
    }

    private async Task ObserveOutputCloseAsync(AudioOutputOwner owner, Task closing, Exception? failure, long confirmed,
        bool replacement)
    {
        try
        {
            await closing.WaitAsync(_nativeCloseGrace).ConfigureAwait(ConfigureAwaitOptions.None);
            return;
        }
        catch (TimeoutException) { }
        lock (RouteGate)
        {
            if (_ended || closing.IsCompleted || !ReferenceEquals(_outputOwner, owner)) { return; }
            if (_detachedCloser is not null)
            {
                owner.CloseTimedOut = true;
                var unavailable = ClosingUnavailable();
                owner.Opening.TrySetException(unavailable);
                FailOutputDemand(unavailable);
                _outputRetired?.TrySetResult();
                return;
            }

            // The owner has left its render loop. Only its own native cleanup can run from here.
            _detachedCloser = owner;
            if (CanRecoverOutput(owner, failure, confirmed, replacement))
            {
                RewindSession(owner, confirmed);
                StartOutputOwner(owner.Provider, owner.Opening, replacement: true, protection: owner.TakeProtection());
                return;
            }
            FinishOutput(owner.Opening);
            if (failure is not null && owner.Opening.Task.IsCompletedSuccessfully) { FailOutputDemand(failure); }
        }
    }

    private void RewindSession(AudioOutputOwner owner, long confirmed)
    {
        owner.Protection.Rewind(confirmed);
        RewindOutput(confirmed);
    }

    private void CompleteOutputClose(AudioOutputOwner owner, TaskCompletionSource closing)
    {
        closing.TrySetResult();
        lock (RouteGate)
        {
            if (!ReferenceEquals(_detachedCloser, owner)) { return; }
            _detachedCloser = null;
            if (!_ended && _outputOwner is { CloseTimedOut: true } waiting)
            {
                // Its render loop already retired and its requests were refused. The free slot can hold its close.
                _detachedCloser = waiting;
                FinishOutput(waiting.Opening);
            }
        }
    }

    private static AudioUnavailableException ClosingUnavailable() =>
        new("Audio output is waiting for a previous native route to close.");

    private sealed class AudioOutputOwner(IAudioOutputProvider provider, TaskCompletionSource opening,
        AudioOverloadProtection protection)
    {
        private AudioOverloadProtection? _protection = protection;
        internal IAudioOutputProvider Provider => provider;
        internal TaskCompletionSource Opening => opening;
        internal bool Background { get; } = provider.UseBackgroundOutput;
        internal bool CloseTimedOut { get; set; }

        internal AudioOverloadProtection Protection =>
            _protection ?? throw new InvalidOperationException("The native audio owner no longer owns the mix session.");

        internal AudioOverloadProtection TakeProtection()
        {
            var retained = Protection;
            _protection = null;
            return retained;
        }

        internal void ReleaseProtection()
        {
            _protection?.Dispose();
            _protection = null;
        }
    }
}
