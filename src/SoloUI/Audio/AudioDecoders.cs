using System.Buffers.Binary;
using NLayer;
using NVorbis;

namespace SoloUI.Audio;

internal static class AudioDecoders
{
    // Codec and stream lifetimes can finish after the application dispatcher stops.
    internal static async ValueTask<IPcmSource> OpenAsync(Stream stream, bool leaveOpen, CancellationToken cancellationToken)
    {
        byte[] header = new byte[12];
        try
        {
            long start = stream.CanSeek ? stream.Position : 0;
            await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8).SequenceEqual("WAVE"u8))
            {
                return await WaveDecoder.OpenAsync(stream, BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)),
                    leaveOpen, cancellationToken).ConfigureAwait(false);
            }

            if (!stream.CanSeek)
            {
                throw new NotSupportedException("Compressed audio requires a seekable input.");
            }

            if (start != 0) { throw new NotSupportedException("Open compressed audio at the beginning of its own stream."); }
            if (header.AsSpan(0, 4).SequenceEqual("OggS"u8))
            {
                return await AudioCodecWork.RunAsync(() =>
                {
                    stream.Position = 0;
                    return Wrap(stream, leaveOpen, new VorbisReader(stream, false));
                }, cancellationToken).ConfigureAwait(false);
            }

            if (header.AsSpan(0, 3).SequenceEqual("ID3"u8) || (header[0] == 255 && (header[1] & 0xE6) == 0xE2))
            {
                return await AudioCodecWork.RunAsync(() =>
                {
                    stream.Position = 0;
                    return Wrap(stream, leaveOpen, new MpegFile(stream));
                }, cancellationToken).ConfigureAwait(false);
            }

            throw new NotSupportedException("The encoded audio format is unsupported.");
        }
        catch (Exception error)
        {
            if (!leaveOpen)
            {
                try { await stream.DisposeAsync().ConfigureAwait(false); }
                catch (Exception cleanup) { throw AudioWork.CombineFailure(error, cleanup); }
            }
            throw;
        }
    }

    internal static ValueTask<TimeSpan?> ReadDurationAsync(IPcmSource source, CancellationToken token) =>
        source is CompressedDecoder compressed ? compressed.ReadDurationAsync(token) : new(source.Duration);

    internal static bool IsNativeCompressed(IPcmSource source) => !OperatingSystem.IsBrowser() && source is CompressedDecoder;

    internal static ValueTask<int> ReadPlaybackAsync(IPcmSource source, Memory<float> samples, CancellationToken token) =>
        !OperatingSystem.IsBrowser() && source is CompressedDecoder compressed
            ? new(compressed.Decode(samples, token))
            : source.ReadAsync(samples, token);

    internal static int ReadCompressedClip(IPcmSource source, Memory<float> samples, CancellationToken token) =>
        ((CompressedDecoder)source).Decode(samples, token);

    private static CompressedDecoder Wrap(Stream stream, bool leaveOpen, MpegFile decoder)
    {
        try
        {
            float[]? preroll = null;
            TimeSpan Seek(TimeSpan position, CancellationToken token)
            {
                int channels = decoder.Channels;
                int frameBytes = channels * sizeof(float);
                long target = (long)(position.TotalSeconds * decoder.SampleRate);
                // Decode from before the target so Layer III has a bit reservoir and synthesis history at the join.
                long start = Math.Max(0, target - decoder.SampleRate / 2);
                decoder.Position = start * frameBytes;
                long remaining = target - decoder.Position / frameBytes;
                while (remaining > 0)
                {
                    token.ThrowIfCancellationRequested();
                    preroll ??= new float[2048];
                    int samples = (int)Math.Min(remaining, preroll.Length / channels) * channels;
                    int read = decoder.ReadSamples(preroll, 0, samples);
                    if (read == 0) { break; }
                    remaining -= read / channels;
                }
                return decoder.Time;
            }
            return new CompressedDecoder(stream, leaveOpen, decoder, Format(decoder.SampleRate, decoder.Channels),
                decoder.ReadSamples, () => decoder.Duration, decoder.CanSeek ? Seek : null);
        }
        catch
        {
            decoder.Dispose();
            throw;
        }
    }

    private static CompressedDecoder Wrap(Stream stream, bool leaveOpen, VorbisReader decoder)
    {
        try
        {
            PcmFormat format = Format(decoder.SampleRate, decoder.Channels);
            return new CompressedDecoder(stream, leaveOpen, decoder, format, decoder.ReadSamples,
                () => decoder.TotalTime, (position, _) =>
                {
                    decoder.TimePosition = position;
                    return decoder.TimePosition;
                });
        }
        catch
        {
            decoder.Dispose();
            throw;
        }
    }

    internal static PcmFormat Format(int sampleRate, int channels) =>
        channels is 1 or 2 && sampleRate is > 0 and <= 384_000
            ? new PcmFormat(sampleRate, channels)
            : throw new NotSupportedException("The audio sample rate or channel layout is unsupported.");

    private sealed class CompressedDecoder(Stream stream, bool leaveOpen, IDisposable decoder, PcmFormat format,
        Func<float[], int, int, int> read, Func<TimeSpan> duration, Func<TimeSpan, CancellationToken, TimeSpan>? seek) : IPcmSource
    {
        private float[] _samples = [];
        private TimeSpan? _duration;
        public PcmFormat Format => format;
        public TimeSpan? Duration => _duration ??= duration();
        public bool CanSeek => seek is not null;

        internal ValueTask<TimeSpan?> ReadDurationAsync(CancellationToken token) =>
            AudioCodecWork.RunAsync(() => Duration, token);

        public ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken) =>
            AudioCodecWork.RunAsync(() => Decode(samples, cancellationToken), cancellationToken);

        internal int Decode(Memory<float> samples, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_samples.Length < samples.Length) { _samples = new float[samples.Length]; }
            int count = read(_samples, 0, samples.Length);
            if (count % format.Channels != 0) { throw new InvalidDataException("The decoder returned a partial frame."); }
            _samples.AsSpan(0, count).CopyTo(samples.Span);
            return count / format.Channels;
        }

        public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
        {
            var reposition = seek ?? throw new NotSupportedException("This audio source cannot seek.");
            return AudioCodecWork.RunAsync(() => reposition(position, cancellationToken), cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            try { decoder.Dispose(); }
            finally { if (!leaveOpen) { await stream.DisposeAsync(); } }
        }
    }
}
