namespace SoloUI.Audio;

/// <summary>Immutable short audio that can be played repeatedly and concurrently.</summary>
public sealed class SoundClip
{
    private const int _maximumSamples = 480_000;
    private AudioResampler? _outputKernel;
    internal float[] Samples { get; }
    internal AudioResampler OutputKernel => _outputKernel ??= new AudioResampler(Format.SampleRate, AudioReadBuffer.Rate);

    /// <summary>Gets the rate and channel count of the clip.</summary>
    public PcmFormat Format { get; }

    private SoundClip(PcmFormat format, float[] samples)
    {
        Format = format;
        Samples = samples;
    }

    /// <summary>Copies complete interleaved frames into an independent sound clip.</summary>
    public static SoundClip FromPcm(PcmFormat format, ReadOnlySpan<float> samples)
    {
        format.Validate();
        if (samples.IsEmpty || samples.Length % format.Channels != 0 || samples.Length > ClipLimit(format))
        {
            throw new ArgumentException("Supply whole frames for a short sound clip. Use a player for longer audio.", nameof(samples));
        }
        return new SoundClip(format, samples.ToArray());
    }

    /// <summary>Decodes a short audio stream. The stream remains open unless ownership is transferred.</summary>
    public static async ValueTask<Result<SoundClip, Exception>> LoadAsync(
        Stream stream, bool leaveOpen = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            return new(await AudioWork.RunAsync(() => DecodeAsync(stream, leaveOpen, cancellationToken)));
        }
        catch (Exception error) when (AudioWork.IsExpected(error))
        {
            return new(error);
        }
    }

    private static async ValueTask<SoundClip> DecodeAsync(Stream stream, bool leaveOpen, CancellationToken cancellationToken)
    {
        var decoder = await AudioDecoders.OpenAsync(stream, leaveOpen, cancellationToken);
        await using var lifetime = decoder;
        var clip = new ClipBuilder(decoder.Format);
        if (AudioDecoders.IsNativeCompressed(decoder))
        {
            return await AudioCodecWork.RunAsync(() => DecodeCompressedClip(decoder, clip, cancellationToken), cancellationToken);
        }
        while (true)
        {
            await Task.Yield();
            int frames = await decoder.ReadAsync(clip.Buffer, cancellationToken);
            if (frames == 0) { return clip.Finish(); }
            clip.Add(frames);
        }
    }

    private static SoundClip DecodeCompressedClip(IPcmSource decoder, ClipBuilder clip, CancellationToken token)
    {
        while (true)
        {
            int frames = AudioDecoders.ReadCompressedClip(decoder, clip.Buffer, token);
            if (frames == 0) { return clip.Finish(); }
            clip.Add(frames);
        }
    }

    private sealed class ClipBuilder(PcmFormat format)
    {
        private readonly List<float> _samples = [];
        private readonly int _limit = ClipLimit(format);
        internal float[] Buffer { get; } = new float[4096];

        internal void Add(int frames)
        {
            int count = frames * format.Channels;
            if (count > _limit - _samples.Count)
            {
                throw new NotSupportedException("This asset exceeds the clip limit. Use a player to stream it.");
            }
            _samples.AddRange(Buffer.AsSpan(0, count));
        }

        internal SoundClip Finish() => _samples.Count != 0
            ? new SoundClip(format, _samples.ToArray())
            : throw new InvalidDataException("The audio clip contains no samples.");
    }

    private static int ClipLimit(PcmFormat format) => Math.Min(_maximumSamples, 5 * format.SampleRate * format.Channels);
}

internal static class AudioWork
{
    internal static async Task<T> RunAsync<T>(Func<ValueTask<T>> operation)
    {
        await Task.Yield();
        return await operation();
    }

    internal static bool IsExpected(Exception error) => error is IOException or InvalidDataException or ArgumentException or
        NotSupportedException or OperationCanceledException or AudioUnavailableException or AudioActivationRequiredException or
        DllNotFoundException or EntryPointNotFoundException ||
        error is AggregateException aggregate && aggregate.InnerExceptions.Count != 0 && aggregate.InnerExceptions.All(IsExpected);

    internal static Exception CombineFailure(Exception primary, Exception cleanup)
    {
        var failures = new AggregateException(primary, cleanup);
        return primary is IOException && IsExpected(cleanup) ? new IOException(primary.Message, failures) : failures;
    }
}
