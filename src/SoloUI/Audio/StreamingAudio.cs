using System.Buffers.Binary;
using SharpJaad.AAC;

namespace SoloUI.Audio;

internal sealed class StreamingAudio(Uri address, Action changed) : IPcmSource
{
    internal Uri Address { get; } = address;
    private AudioRanges? _file;
    private readonly byte[] _packet = new byte[8192];
    private readonly SampleBuffer _pcm = new();
    private AacIndex? _metadata;
    private AacIndex Index => _metadata ?? throw new InvalidOperationException("Stream not open.");
    private Decoder? _decoder;
    private int _sample;
    private int _skip;
    private int _cursor;
    private long _remaining;
    private volatile bool _waiting;

    internal bool Waiting => _waiting;
    public PcmFormat Format => Index.Format;
    public bool CanSeek => true;
    public bool SupportsBackgroundReads => true;
    public TimeSpan? Duration => TimeSpan.FromSeconds((double)Index.Frames / Format.SampleRate);

    internal async ValueTask<IPcmSource> OpenAsync(CancellationToken token)
    {
        _file = new AudioRanges(Address);
        _metadata = await AacIndex.ReadAsync(_file, token);
        _pcm.SetBigEndian(false);
        Reset(0);
        return this;
    }

    private void Reset(long frame)
    {
        long absolute = frame + Index.Start;
        // Decode one packet before the destination for AAC's overlapping transform.
        _sample = Math.Max(0, (int)(absolute / 1024) - 1);
        _skip = (int)(absolute - (_sample * 1024L));
        _remaining = Index.Frames - frame;
        _cursor = 1024;
        _decoder = null;
    }

    public ValueTask<TimeSpan> SeekAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long frame = Math.Clamp((long)Math.Round(position.TotalSeconds * Format.SampleRate), 0, Index.Frames);
        Reset(frame);
        return new(TimeSpan.FromSeconds((double)frame / Format.SampleRate));
    }

    public async ValueTask<int> ReadAsync(Memory<float> samples, CancellationToken cancellationToken)
    {
        while (_remaining > 0 && _cursor == 1024)
        {
            int size = Index.Sizes[_sample];
            var read = (_file ?? throw new ObjectDisposedException(nameof(StreamingAudio)))
                .ReadAsync(Index.Offsets[_sample], _packet.AsMemory(0, size), cancellationToken);
            bool pending = !read.IsCompleted;
            if (pending) { _waiting = true; changed(); }
            try { await read; }
            finally
            {
                if (pending) { _waiting = false; changed(); }
            }
            _decoder ??= new Decoder(Index.Configuration);
            _decoder.DecodeFrame(_packet, 0, size, _pcm);
            if (_pcm.Data.Length != 2048 * Format.Channels) { throw new InvalidDataException("Unexpected AAC frame size."); }
            _sample++;
            _cursor = Math.Min(1024, _skip);
            _skip -= _cursor;
        }
        int channels = Format.Channels;
        int count = (int)Math.Min(_remaining, Math.Min(1024 - _cursor, samples.Length / channels));
        for (int i = 0; i < count * channels; i++)
        {
            int offset = (_cursor * channels + i) * 2;
            samples.Span[i] = BinaryPrimitives.ReadInt16LittleEndian(_pcm.Data.AsSpan(offset)) / 32768f;
        }
        _cursor += count;
        _remaining -= count;
        return count;
    }

    public ValueTask DisposeAsync()
    {
        _file?.Dispose();
        _file = null;
        return default;
    }
}
