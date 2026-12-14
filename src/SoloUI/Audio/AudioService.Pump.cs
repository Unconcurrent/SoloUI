using System.Diagnostics;
using SoloUI.Platform;

namespace SoloUI.Audio;

public sealed partial class AudioService
{
    private async Task PumpAsync(AudioOutputOwner owner, bool replacement)
    {
        var opening = owner.Opening;
        while (true)
        {
            var timeline = new OutputTimeline();
            var failure = await PumpRouteAsync(owner, timeline, replacement);
            lock (RouteGate)
            {
                if (!ReferenceEquals(_outputOwner, owner)) { return; }
                if (!CanRecoverOutput(owner, failure, timeline.Confirmed, replacement))
                {
                    FinishOutput(opening);
                    if (!_ended && failure is not null && opening.Task.IsCompletedSuccessfully)
                    {
                        FailOutputDemand(failure);
                    }
                    return;
                }
                RewindSession(owner, timeline.Confirmed);
            }

            replacement = true;
        }
    }

    private bool CanRecoverOutput(AudioOutputOwner owner, Exception? failure, long confirmed, bool replacement) =>
        !_ended && !owner.CloseTimedOut && _outputRetired is null && failure is not null &&
        owner.Opening.Task.IsCompletedSuccessfully && (!replacement || confirmed != 0) &&
        (_pendingOutputRequests != 0 || HasOutputDemand());

    private void FinishOutput(TaskCompletionSource opening)
    {
        if (!ReferenceEquals(_opening, opening)) { return; }
        _opening = null;
        _outputOwner?.ReleaseProtection();
        _outputOwner = null;
        Volatile.Write(ref _outputGeometry, null);
        _backgroundOutput = null;
        _outputRetired?.TrySetResult();
        _outputRetired = null;
    }

    private void OutputFaulted(AudioOutputOwner owner, Exception error)
    {
        lock (RouteGate)
        {
            if (!ReferenceEquals(_outputOwner, owner)) { return; }
            var opening = owner.Opening;
            FinishOutput(opening);
            if (_ended) { return; }
            var failure = new AudioUnavailableException("The audio output worker failed.", error);
            opening.TrySetException(failure);
            FailOutputDemand(failure);
            Post(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error));
        }
    }

    private void FailOutputDemand(Exception failure)
    {
        for (int slot = 0; slot < _voices.Length; slot++)
        {
            if (ReadVoice(slot) is { } voice) { CompleteVoice(voice, new(failure)); }
        }
        for (int slot = 0; slot < _players.Length; slot++) { ReadPlayer(slot)?.FailOutput(failure); }
    }

    private void RewindOutput(long confirmed)
    {
        if (Volatile.Read(ref _ended)) { return; }
        for (int slot = 0; slot < _voices.Length; slot++)
        {
            if (ReadVoice(slot) is not { } voice) { continue; }
            voice.FramesMixed -= Math.Clamp(voice.MixedThrough - confirmed, 0, voice.FramesMixed);
            voice.MixedThrough = 0;
            voice.EndFrame = null;
        }
        for (int slot = 0; slot < _players.Length; slot++) { ReadPlayer(slot)?.RewindOutput(); }
    }

    private async ValueTask<Exception?> PumpRouteAsync(AudioOutputOwner owner, OutputTimeline timeline, bool replacement)
    {
        var provider = owner.Provider;
        var opening = owner.Opening;
        var protection = owner.Protection;
        IAudioOutput? output = null;
        bool registered = false;
        Exception? failure = null;
        try
        {
            output = await provider.OpenAsync(Lifetime);
            if (output.Format != new PcmFormat(AudioReadBuffer.Rate, 2) || output.BlockFrames is < 1 or > AudioReadBuffer.Rate ||
                output is IPreparedAudioOutput && output.BlockFrames > AudioReadBuffer.Capacity)
            {
                throw new AudioUnavailableException("The audio provider returned an incompatible output format.");
            }
            lock (RouteGate)
            {
                Lifetime.ThrowIfCancellationRequested();
                int blockFrames = Math.Min(output.BlockFrames, AudioReadBuffer.Capacity);
                int preroll = Math.Clamp(output.PrerollFrames, blockFrames, AudioReadBuffer.Capacity);
                Volatile.Write(ref _outputGeometry, new OutputGeometry(blockFrames, preroll, output is IPreparedAudioOutput));
                _host.ActiveOutput = output;
                registered = true;
            }
            var samples = new float[output.BlockFrames * 2];
            protection.Configure(output.BlockFrames);
            opening.TrySetResult();
            if (output is IPreparedAudioOutput prepared)
            {
                await PlayPreparedAsync(prepared, timeline, protection, samples, provider.UseBackgroundOutput);
            }
            else
            {
                await PlayLegacyAsync(output, timeline, protection, samples, provider.UseBackgroundOutput);
            }
            RewindOutput(timeline.Confirmed);
        }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { opening.TrySetCanceled(Lifetime); }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            if (registered && !Volatile.Read(ref _ended) && output is IPreparedAudioOutput prepared)
            {
                long acknowledged = prepared.LastConfirmedFrames;
                if (acknowledged > timeline.Confirmed) { ConfirmPosition(timeline, acknowledged); }
            }
            failure = error is AudioActivationRequiredException or AudioUnavailableException ? error :
                new AudioUnavailableException("The audio route failed.", error);
            opening.TrySetException(failure);
        }
        finally
        {
            bool dispose;
            lock (RouteGate)
            {
                dispose = output is not null && (!registered || _host.ActiveOutput == output || !_ended);
                if (dispose && _host.ActiveOutput == output) { _host.ActiveOutput = null; }
            }
            if (dispose && output is not null)
            {
                var closing = owner.Background ? WatchOutputClose(owner, failure, timeline.Confirmed, replacement) : null;
                try { output.Dispose(); }
                catch (Exception error) when (AudioWork.IsExpected(error))
                {
                    failure ??= new AudioUnavailableException("Closing the audio route failed.", error);
                }
                finally { if (closing is not null) { CompleteOutputClose(owner, closing); } }
            }
            if (!opening.Task.IsCompleted)
            {
                opening.TrySetException(new AudioUnavailableException("The audio route retired during opening."));
            }
        }
        return failure;
    }

    private async ValueTask PlayLegacyAsync(IAudioOutput output, OutputTimeline timeline, AudioOverloadProtection protection,
        float[] samples, bool background)
    {
        var mix = new RenderBlock();
        while (await WaitForOutputDemandAsync(background))
        {
            Lifetime.ThrowIfCancellationRequested();
            var version = OutputSignal.Capture();
            if (Volatile.Read(ref _ended) || !HasOutputDemand()) { continue; }
            var wait = OutputSignal.Prepare(version, includesSupply: false);
            int queued;
            try { queued = await output.WaitForBlockAsync(wait); }
            catch (OperationCanceledException) when (wait.IsCancellationRequested && !Lifetime.IsCancellationRequested) { continue; }
            Lifetime.ThrowIfCancellationRequested();
            ConfirmPosition(timeline, timeline.Submitted - Math.Clamp(queued, 0, timeline.Submitted));
            protection.Confirm(timeline.Confirmed);
            if (!await WaitForOutputDemandAsync(background)) { break; }
            Lifetime.ThrowIfCancellationRequested();
            mix.Capture(this);
            int preview = mix.Mix(samples, timeline, protection.ClearPreview());
            protection.Protect(samples, preview, timeline.Submitted);
            await output.WriteAsync(samples, Lifetime);
            timeline.Submit(output.BlockFrames);
        }
    }

    private async ValueTask PlayPreparedAsync(IPreparedAudioOutput output, OutputTimeline timeline,
        AudioOverloadProtection protection, float[] samples, bool background)
    {
        int preroll = Math.Clamp(output.PrerollFrames, output.BlockFrames, AudioReadBuffer.Capacity);
        int retention = Math.Max(AudioReadBuffer.Capacity * 2, output.PrerollFrames);
        bool started = false;
        long refillStarted = 0;
        var mix = new RenderBlock();
        while (await WaitForOutputDemandAsync(background))
        {
            Lifetime.ThrowIfCancellationRequested();
            var version = OutputSignal.Capture();
            mix.Capture(this);
            var ready = mix.Readiness();
            ConfirmPosition(timeline, timeline.Confirmed);
            if (!HasOutputDemand()) { continue; }
            long? completion = mix.PendingCompletion(ready.Frames, timeline.Confirmed);

            int renderable = RenderableFrames(ready, timeline, output.BlockFrames, retention, started);
            if (!started && timeline.Submitted != 0 && (timeline.Submitted >= preroll || renderable == 0))
            {
                await output.StartAsync(Lifetime);
                started = true;
                continue;
            }

            bool waitForPreroll = !started && timeline.Submitted == 0 && ready.Frames < preroll && ready.FiniteFrames == 0;
            int frames = waitForPreroll ? 0 : Math.Min(renderable, output.BlockFrames);
            if (!started && frames != 0) { frames = (int)Math.Min(frames, preroll - timeline.Submitted); }
            TimeSpan refillDelay = started
                ? RefillDelay(timeline, output.BlockFrames, frames, ready.ContinuingFrames, ref refillStarted) : TimeSpan.Zero;
            if (refillDelay > TimeSpan.Zero) { frames = 0; }
            var token = OutputSignal.Prepare(version, includesSupply: frames == 0);
            using var refill = StartRefillWait(refillDelay, ref token);
            try
            {
                token.ThrowIfCancellationRequested();
                AudioOutputProgress progress;
                if (frames != 0)
                {
                    if (!started && timeline.Submitted != 0)
                    {
                        var corked = await output.WaitAsync(0, long.MaxValue, token);
                        token.ThrowIfCancellationRequested();
                        if (corked.WritableFrames == 0)
                        {
                            await output.StartAsync(Lifetime);
                            started = true;
                            continue;
                        }
                        frames = Math.Min(frames, corked.WritableFrames);
                    }
                    progress = await output.WaitAsync(frames, long.MaxValue, token);
                }
                else
                {
                    var awaiting = await WaitForPreparedProgressAsync(output, timeline, started, completion, token);
                    if (awaiting is not { } observed) { continue; }
                    progress = observed;
                }

                ConfirmPosition(timeline, progress.ConsumedFrames);
                mix.Capture(this);
                if (token.IsCancellationRequested) { continue; }
                frames = Math.Min(frames, mix.Readiness().Frames);
                int preview = frames == 0 ? 0 : mix.Mix(samples.AsSpan(0, frames * 2), timeline, protection.ClearPreview());
                protection.Confirm(timeline.Confirmed);
                if (frames != 0)
                {
                    // Commit this dry snapshot. Later controls can still revise the borrowed preview.
                    protection.Protect(samples.AsSpan(0, frames * 2), preview, timeline.Submitted);
                    await output.WriteAsync(samples.AsMemory(0, frames * 2), Lifetime);
                    timeline.Submit(frames);
                    if (ready.ContinuingFrames >= frames) { refillStarted = 0; }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested && !Lifetime.IsCancellationRequested) { }
        }
    }

    private static async ValueTask<AudioOutputProgress?> WaitForPreparedProgressAsync(IPreparedAudioOutput output,
        OutputTimeline timeline, bool started, long? completion, CancellationToken token)
    {
        if (!started || timeline.Submitted == timeline.Confirmed)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        }
        if (completion is { } fence)
        {
            return fence == timeline.Submitted ? await output.DrainAsync(fence, token) : await output.AcknowledgeAsync(fence, token);
        }
        long watermark = Math.Min(timeline.Submitted, timeline.Confirmed + output.BlockFrames);
        return await output.WaitAsync(0, watermark, token);
    }

    private static TimeSpan RefillDelay(OutputTimeline timeline, int blockFrames, int requested,
        int continuingFrames, ref long started)
    {
        if (continuingFrames >= requested) { return TimeSpan.Zero; }
        if (started == 0) { started = Stopwatch.GetTimestamp(); }
        long ahead = timeline.Submitted - timeline.Confirmed;
        long spare = Math.Clamp(ahead - 2L * blockFrames, 0L, Math.Min(2L * blockFrames, AudioReadBuffer.Rate / 50));
        var remaining = TimeSpan.FromSeconds((double)spare / AudioReadBuffer.Rate) - Stopwatch.GetElapsedTime(started);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private static CancellationTokenSource? StartRefillWait(TimeSpan delay, ref CancellationToken token)
    {
        if (delay <= TimeSpan.Zero) { return null; }
        var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(delay);
        token = wait.Token;
        return wait;
    }

    private static int RenderableFrames(AudioReadiness ready, OutputTimeline timeline, int block, int retention, bool started)
    {
        long ahead = timeline.Submitted - timeline.Confirmed;
        // Finite or hungry routes can use the preview available now and pad only the detector.
        long previewMargin = Math.Max(2L * block, block + (long)AudioOverloadProtection.Lookahead);
        int renderable = !started || ahead <= previewMargin
            ? ready.Frames : Math.Max(ready.FiniteFrames, ready.Frames - AudioOverloadProtection.Lookahead);
        return (int)Math.Min(renderable, Math.Max(0, retention - ahead));
    }

    private bool HasOutputDemand()
    {
        for (int slot = 0; slot < _voices.Length; slot++)
        {
            if (ReadVoice(slot) is not null) { return true; }
        }
        for (int slot = 0; slot < _players.Length; slot++)
        {
            if (ReadPlayer(slot)?.ActiveRenderLane is not null) { return true; }
        }
        return false;
    }

    private async ValueTask<bool> WaitForOutputDemandAsync(bool background)
    {
        while (!Volatile.Read(ref _ended))
        {
            if (HasOutputDemand()) { return true; }
            TaskCompletionSource pending;
            lock (RouteGate)
            {
                if (_ended) { return false; }
                if (HasOutputDemand()) { return true; }
                if (_pendingOutputRequests == 0)
                {
                    // The next play waits for this native route to close before admitting frames.
                    _outputRetired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    return false;
                }
                pending = new TaskCompletionSource(background ?
                    TaskCreationOptions.RunContinuationsAsynchronously : TaskCreationOptions.None);
                Volatile.Write(ref _outputDemand, pending);
            }
            await pending.Task;
            Volatile.Write(ref _outputDemand, null);
        }
        return false;
    }

    private void ConfirmPosition(OutputTimeline timeline, long consumed)
    {
        timeline.ConfirmPosition(consumed);
        for (int slot = 0; slot < _players.Length; slot++)
        {
            ReadPlayer(slot)?.ConfirmRender(timeline.Confirmed);
        }
        for (int slot = 0; slot < _voices.Length; slot++)
        {
            var voice = ReadVoice(slot);
            if (voice?.EndFrame is { } end && end <= timeline.Confirmed) { CompleteVoice(voice, new(true)); }
        }
    }
}
