namespace SoloUI.Audio;

/// <summary>Describes interleaved mono or stereo floating-point PCM.</summary>
public readonly record struct PcmFormat
{
    /// <summary>Creates a format from its rate in hertz and channel count.</summary>
    public PcmFormat(int sampleRate, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sampleRate, 384_000);
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 2);
        SampleRate = sampleRate;
        Channels = channels;
    }

    /// <summary>Gets the number of frames per second.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the number of samples per frame.</summary>
    public int Channels { get; }

    internal void Validate()
    {
        if (SampleRate == 0)
        {
            throw new ArgumentException("A PCM format must specify a sample rate.", nameof(PcmFormat));
        }
    }
}

/// <summary>Supplies interleaved PCM to a player. One read at a time is outstanding.</summary>
public interface IPcmSource : IAsyncDisposable
{
    /// <summary>Gets the constant sample rate and channel count.</summary>
    PcmFormat Format { get; }

    /// <summary>Gets the duration when known.</summary>
    TimeSpan? Duration => null;

    /// <summary>Gets whether this source supports repositioning.</summary>
    bool CanSeek => false;

    /// <summary>
    /// Gets whether playback may start reads on a worker when one is available.
    /// Reads stay serialized with seeks and retirement.
    /// </summary>
    bool SupportsBackgroundReads => false;

    /// <summary>Fills a borrowed buffer and returns whole frames, with zero indicating end of input.</summary>
    ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken);

    /// <summary>Repositions the source and returns the actual landed position.</summary>
    ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken) =>
        ValueTask.FromException<TimeSpan>(new NotSupportedException("This PCM source cannot seek."));
}
