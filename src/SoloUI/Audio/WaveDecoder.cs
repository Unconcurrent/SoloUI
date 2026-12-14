using System.Buffers.Binary;

namespace SoloUI.Audio;

internal sealed class WaveDecoder(Stream stream, bool leaveOpen, PcmFormat format, long dataStart, uint dataBytes,
    int sampleBytes, bool floatingPoint) : IPcmSource
{
    private readonly int _frameBytes = sampleBytes * format.Channels;
    private byte[] _buffer = [];
    private long _position;
    public PcmFormat Format => format;
    public TimeSpan? Duration => TimeSpan.FromSeconds((double)(dataBytes / _frameBytes) / format.SampleRate);
    public bool CanSeek => stream.CanSeek;

    // Finish parsing and releasing an outstanding audio read independently of dispatcher delivery.
    internal static async ValueTask<WaveDecoder> OpenAsync(Stream stream, uint riffLength, bool leaveOpen, CancellationToken token)
    {
        byte[] header = new byte[40];
        byte[]? scratch = null;
        long remaining = (long)riffLength - 4;
        PcmFormat format = default;
        int sampleBytes = 0;
        bool floatingPoint = false;
        while (remaining >= 8)
        {
            token.ThrowIfCancellationRequested();
            await stream.ReadExactlyAsync(header.AsMemory(0, 8), token).ConfigureAwait(false);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
            long padded = (long)length + (length & 1);
            remaining -= 8;
            if (padded > remaining) { throw new InvalidDataException("A WAVE chunk extends beyond the RIFF boundary."); }
            if (header.AsSpan(0, 4).SequenceEqual("data"u8))
            {
                if (sampleBytes == 0 || length % (sampleBytes * format.Channels) != 0)
                {
                    throw new InvalidDataException("WAVE data is missing a format or contains a partial frame.");
                }
                long start = stream.CanSeek ? stream.Position : 0;
                if (stream.CanSeek && padded > stream.Length - start) { throw new EndOfStreamException(); }
                return new WaveDecoder(stream, leaveOpen, format, start, length, sampleBytes, floatingPoint);
            }

            remaining -= padded;
            if (header.AsSpan(0, 4).SequenceEqual("fmt "u8))
            {
                if (length < 16) { throw new InvalidDataException("The WAVE format chunk is incomplete."); }
                int count = (int)Math.Min(length, (uint)header.Length);
                await stream.ReadExactlyAsync(header.AsMemory(0, count), token).ConfigureAwait(false);
                (format, sampleBytes, floatingPoint) = ParseFormat(header.AsSpan(0, count));
                padded -= count;
            }

            if (padded == 0) { continue; }
            if (stream.CanSeek) { stream.Seek(padded, SeekOrigin.Current); }
            else
            {
                scratch ??= new byte[4096];
                while (padded > 0)
                {
                    int count = (int)Math.Min(padded, scratch.Length);
                    await stream.ReadExactlyAsync(scratch.AsMemory(0, count), token).ConfigureAwait(false);
                    padded -= count;
                }
            }
        }
        throw new InvalidDataException("The WAVE file has no data chunk.");
    }

    private static (PcmFormat Format, int SampleBytes, bool FloatingPoint) ParseFormat(ReadOnlySpan<byte> header)
    {
        int tag = BinaryPrimitives.ReadUInt16LittleEndian(header);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
        int rate = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
        int alignment = BinaryPrimitives.ReadUInt16LittleEndian(header[12..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
        if (tag == 0xFFFE && header.Length >= 40 && BinaryPrimitives.ReadUInt16LittleEndian(header[16..]) >= 22 &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[18..]) == bits)
        {
            uint channelMask = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
            if (channelMask != 0 && (channels == 1 ? channelMask != 4 : channelMask != 3))
            {
                throw new NotSupportedException("The WAVE channel mask is unsupported.");
            }
            Guid subtype = new(header[24..40]);
            if (subtype == new Guid("00000001-0000-0010-8000-00AA00389B71")) { tag = 1; }
            if (subtype == new Guid("00000003-0000-0010-8000-00AA00389B71")) { tag = 3; }
        }
        if (tag == 1 ? bits is not (8 or 16 or 24 or 32) : tag != 3 || bits != 32)
        {
            throw new NotSupportedException("Only PCM and 32-bit IEEE float WAVE audio are supported.");
        }
        int sampleBytes = bits / 8;
        PcmFormat format = AudioDecoders.Format(rate, channels);
        if (alignment != sampleBytes * channels) { throw new InvalidDataException("Invalid WAVE frame alignment."); }
        return (format, sampleBytes, tag == 3);
    }

    // This tail uses only the current input and its borrowed buffer.
    public async ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
    {
        int frames = (int)Math.Min(samples.Length / format.Channels, (dataBytes - _position) / _frameBytes);
        int bytes = frames * _frameBytes;
        if (bytes == 0) { return 0; }
        if (_buffer.Length < bytes) { _buffer = new byte[bytes]; }
        await stream.ReadExactlyAsync(_buffer.AsMemory(0, bytes), cancellationToken).ConfigureAwait(false);
        _position += bytes;
        Decode(_buffer.AsSpan(0, bytes), samples.Span[..(frames * format.Channels)]);
        return frames;
    }

    private void Decode(ReadOnlySpan<byte> source, Span<float> target)
    {
        for (int index = 0; index < target.Length; index++, source = source[sampleBytes..])
        {
            target[index] = sampleBytes switch
            {
                1 => (source[0] - 128) / 128f,
                2 => BinaryPrimitives.ReadInt16LittleEndian(source) / 32_768f,
                3 => ((source[2] << 24) | (source[1] << 16) | (source[0] << 8)) / 2_147_483_648f,
                _ => floatingPoint ? BinaryPrimitives.ReadSingleLittleEndian(source) :
                    BinaryPrimitives.ReadInt32LittleEndian(source) / 2_147_483_648f,
            };
        }
    }

    public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long frames = (long)Math.Clamp(position.TotalSeconds * format.SampleRate, 0, dataBytes / _frameBytes);
        long offset = frames * _frameBytes;
        stream.Position = dataStart + offset;
        _position = offset;
        return new(TimeSpan.FromSeconds((double)frames / format.SampleRate));
    }

    public ValueTask DisposeAsync() => leaveOpen ? default : stream.DisposeAsync();
}
