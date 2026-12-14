using System.Runtime.ExceptionServices;

namespace SoloUI.Audio;

internal sealed class AudioReadBuffer(int primeFrames, bool nativeProducer, Action? supplyChanged = null)
{
    internal const int Rate = 48_000;
    // Keep device-pending samples alongside read-ahead so a replacement route can replay them exactly.
    internal const int Capacity = Rate / 5;
    private readonly float[] _ring = new float[Capacity * 2];
    private readonly TaskCompletionSource? _primed =
        primeFrames > 0 ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;
    private TaskCompletionSource? _spaceWaiter;
    private long _written;
    private long _confirmed;
    private long _submitted;
    private bool _finished;
    private Exception? _failure;
    private bool _canMix;
    private Action? _supplyChanged = supplyChanged;

    internal bool HasNativeProducer => nativeProducer;
    internal bool IsActive => Volatile.Read(ref _canMix);
    internal int ReadyFrames => IsActive ? (int)(Volatile.Read(ref _written) - _submitted) : 0;
    internal bool Finished => Volatile.Read(ref _finished);

    internal async ValueTask WaitUntilPrimedAsync(CancellationToken token)
    {
        if (_primed is null) { return; }
        await _primed.Task.WaitAsync(token);
        if (Volatile.Read(ref _written) - Volatile.Read(ref _confirmed) < primeFrames && _failure is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    internal void Activate() => Volatile.Write(ref _canMix, true);
    internal void Retire() => Interlocked.Exchange(ref _supplyChanged, null);

    internal (int Frames, bool Finished, Exception? Failure) Mix(Span<float> output, float gain)
    {
        if (!Volatile.Read(ref _canMix)) { return default; }
        int frames = Peek(output, gain);
        _submitted += frames;
        bool finished = Volatile.Read(ref _finished) && _submitted == Volatile.Read(ref _written);
        return (frames, finished, finished ? _failure : null);
    }

    internal int Peek(Span<float> output, float gain)
    {
        // The producer publishes only complete writes and retains all unconfirmed input.
        int frames = Math.Min(ReadyFrames, output.Length / 2);
        int input = (int)(_submitted % Capacity);
        int first = Math.Min(frames, Capacity - input) * 2;
        int samples = frames * 2;
        AddSamples(_ring.AsSpan(input * 2, first), output, gain);
        AddSamples(_ring.AsSpan(0, samples - first), output[first..], gain);
        return frames;
    }

    private static void AddSamples(ReadOnlySpan<float> source, Span<float> output, float gain)
    {
        for (int index = 0; index < source.Length; index++) { output[index] += source[index] * gain; }
    }

    internal void Confirm(int frames)
    {
        Volatile.Write(ref _confirmed, _confirmed + frames);
        Interlocked.Exchange(ref _spaceWaiter, null)?.TrySetResult();
    }

    internal void RewindOutput() => _submitted = _confirmed;

    internal async Task FillAsync(IPcmSource source, int immediateFrames, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resampler = new AudioResampler(source.Format.SampleRate, Rate);
            var input = new AudioInputFrames(source, resampler, nativeProducer);
            long frame = 0;
            float[] mixed = new float[1024];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!nativeProducer && frame >= immediateFrames) { await Task.Yield(); }
                cancellationToken.ThrowIfCancellationRequested();
                int frames = await input.ReadAsync(mixed, frame, cancellationToken).ConfigureAwait(!nativeProducer);
                if (frames == 0) { break; }
                frame += frames;
                int written = 0;
                while (written < frames)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int copied = Enqueue(mixed.AsSpan(written * 2, (frames - written) * 2));
                    written += copied;
                    if (copied == 0) { await WaitForSpaceAsync(cancellationToken).ConfigureAwait(!nativeProducer); }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            // The reader is an application or codec callback. Report its fault at the player boundary.
            _failure = error;
        }
        finally
        {
            Volatile.Write(ref _finished, true);
            _primed?.TrySetResult();
            Volatile.Read(ref _supplyChanged)?.Invoke();
        }
    }

    private int Enqueue(ReadOnlySpan<float> frames)
    {
        long confirmed = Volatile.Read(ref _confirmed);
        int count = (int)Math.Min(frames.Length / 2, Capacity - (_written - confirmed));
        if (count == 0) { return 0; }
        int write = (int)(_written % Capacity);
        int first = Math.Min(count, Capacity - write);
        frames[..(first * 2)].CopyTo(_ring.AsSpan(write * 2));
        frames.Slice(first * 2, (count - first) * 2).CopyTo(_ring);
        long next = _written + count;
        Volatile.Write(ref _written, next);
        if (next - confirmed >= primeFrames) { _primed?.TrySetResult(); }
        Volatile.Read(ref _supplyChanged)?.Invoke();
        return count;
    }

    private Task WaitForSpaceAsync(CancellationToken cancellationToken)
    {
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _spaceWaiter, waiter);
        // Publish the waiter before rechecking space so confirmation sees one side of the handshake.
        if (_written - Volatile.Read(ref _confirmed) < Capacity) { waiter.TrySetResult(); }
        return WaitForSpaceAsync(waiter, cancellationToken);
    }

    private async Task WaitForSpaceAsync(TaskCompletionSource waiter, CancellationToken cancellationToken)
    {
        try { await waiter.Task.WaitAsync(cancellationToken); }
        finally { Interlocked.CompareExchange(ref _spaceWaiter, null, waiter); }
    }
}

internal sealed class AudioInputFrames(IPcmSource source, AudioResampler resampler, bool nativeProducer)
{
    internal const int Capacity = 1024;
    private readonly float[] _samples = new float[Capacity * source.Format.Channels];
    private long _firstFrame;
    private int _frames;
    private bool _ended;
    internal async ValueTask<int> ReadAsync(float[] output, long firstOutput, CancellationToken token)
    {
        int channels = source.Format.Channels;
        int written = 0;
        for (; written < output.Length / 2; written++)
        {
            long frame = firstOutput + written;
            long inputFrame = resampler.SourceFrame(frame);
            long required = inputFrame + resampler.Lookahead;
            if (!_ended && required >= _firstFrame + _frames)
            {
                // Publish available PCM before waiting for a live source to deliver its next chunk.
                if (written != 0) { break; }
                long before = inputFrame - AudioResampler.Radius;
                int retire = (int)Math.Clamp(before - _firstFrame, 0, _frames);
                int keep = _frames - retire;
                _samples.AsSpan(retire * channels, keep * channels).CopyTo(_samples);
                _firstFrame += retire;
                _frames = keep;
                while (!_ended && required >= _firstFrame + _frames)
                {
                    token.ThrowIfCancellationRequested();
                    int count = await source.ReadAsync(_samples.AsMemory(_frames * channels), token).ConfigureAwait(!nativeProducer);
                    if ((uint)count > Capacity - _frames)
                    {
                        throw new InvalidDataException("An audio source returned an invalid frame count.");
                    }
                    _frames += count;
                    _ended = count == 0;
                }
            }
            if (inputFrame >= _firstFrame + _frames) { break; }
            var samples = _samples.AsSpan(0, _frames * channels);
            output[written * 2] = resampler.Sample(samples, frame, _firstFrame, channels, 0);
            output[written * 2 + 1] = channels == 1 ? output[written * 2] :
                resampler.Sample(samples, frame, _firstFrame, channels, 1);
        }
        return written;
    }

}
