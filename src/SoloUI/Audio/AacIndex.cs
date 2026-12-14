using System.Buffers.Binary;

namespace SoloUI.Audio;

// Index only the audio track. Individual samples stay on the server until the player needs them.
internal sealed record AacIndex(PcmFormat Format, byte[] Configuration, long[] Offsets, int[] Sizes, long Start, long Frames)
{
    internal static async Task<AacIndex> ReadAsync(AudioRanges file, CancellationToken token)
    {
        var header = new byte[16];
        long position = 0;
        for (int box = 0; box < 4096; box++)
        {
            await file.ReadAsync(position, header.AsMemory(0, 8), token);
            long size = U32(header, 0);
            int prefix = 8;
            if (size == 1)
            {
                await file.ReadAsync(position + 8, header.AsMemory(8), token);
                size = I64(header, 8);
                prefix = 16;
            }
            if (size < prefix) { break; }
            if (header.AsSpan(4, 4).SequenceEqual("moov"u8))
            {
                if (size > 8 * 1024 * 1024) { throw new NotSupportedException("The MP4 index exceeds 8 MiB."); }
                var data = new byte[(int)size - prefix];
                await file.ReadAsync(position + prefix, data, token);
                return Parse(data);
            }
            if (size > long.MaxValue - position) { throw new InvalidDataException("Invalid MP4 offset."); }
            position += size;
        }
        throw new InvalidDataException("Missing MP4 movie index.");
    }

    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);
    private static int Count(ReadOnlySpan<byte> data, int offset) => checked((int)U32(data, offset));
    private static long I64(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt64BigEndian(data[offset..]);

    private static ReadOnlySpan<byte> Box(ReadOnlySpan<byte> data, ReadOnlySpan<byte> name, int skip = 0)
    {
        while (data.Length >= 8)
        {
            int size = Count(data, 0);
            if (size < 8 || size > data.Length) { throw new InvalidDataException("Invalid MP4 box."); }
            if (data.Slice(4, 4).SequenceEqual(name) && skip-- == 0) { return data[8..size]; }
            data = data[size..];
        }
        return default;
    }

    private static AacIndex Parse(ReadOnlySpan<byte> movie)
    {
        try
        {
            for (int i = 0; i < 256; i++)
            {
                var track = Box(movie, "trak"u8, i);
                if (track.IsEmpty) { break; }
                var media = Box(track, "mdia"u8);
                if (!Box(media, "hdlr"u8).Slice(8, 4).SequenceEqual("soun"u8)) { continue; }
                var table = Box(Box(media, "minf"u8), "stbl"u8);
                var entry = Box(Box(table, "stsd"u8)[8..], "mp4a"u8);
                if (entry.IsEmpty) { continue; }
                var config = ConfigurationBytes(Box(entry[28..], "esds"u8)[4..]);
                int profile = config[0] >> 3;
                int frequency = ((config[0] & 7) << 1) | (config[1] >> 7);
                int channels = (config[1] >> 3) & 15;
                ReadOnlySpan<int> rates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];
                if (profile != 2 || channels is not (1 or 2) || frequency >= rates.Length || (config[1] & 4) != 0)
                {
                    throw new NotSupportedException("Expected mono or stereo AAC-LC with 1024 samples per frame.");
                }
                var format = new PcmFormat(rates[frequency], channels);
                var sizes = Box(table, "stsz"u8);
                int count = Count(sizes, 8);
                if (count is < 1 or > 512000) { throw new NotSupportedException("Unsupported AAC sample count."); }
                var offsets = new long[count];
                var lengths = new int[count];
                ReadChunks(table, sizes, offsets, lengths);
                var edit = Box(Box(track, "edts"u8), "elst"u8);
                long start = 0;
                long frames = count * 1024L;
                if (!edit.IsEmpty && Count(edit, 4) == 1)
                {
                    var mvhd = Box(movie, "mvhd"u8);
                    long scale = U32(mvhd, mvhd[0] == 1 ? 20 : 12);
                    long duration = edit[0] == 1 ? I64(edit, 8) : U32(edit, 8);
                    start = edit[0] == 1 ? I64(edit, 16) : Count(edit, 12);
                    if (start < 0 || start >= frames || scale <= 0 || duration <= 0) { throw new InvalidDataException(); }
                    frames = Math.Min(frames - start, checked(duration * format.SampleRate) / scale);
                }
                return new(format, config, offsets, lengths, start, frames);
            }
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Invalid AAC track index.", error);
        }
        throw new NotSupportedException("Expected a non-fragmented M4A file containing AAC-LC.");
    }

    private static void ReadChunks(ReadOnlySpan<byte> table, ReadOnlySpan<byte> sizes, long[] offsets, int[] lengths)
    {
        var mapping = Box(table, "stsc"u8);
        var chunks = Box(table, "stco"u8);
        bool wide = chunks.IsEmpty;
        if (wide) { chunks = Box(table, "co64"u8); }
        int entries = Count(mapping, 4);
        int fixedSize = Count(sizes, 4);
        int sample = 0;
        int row = 0;
        if (entries == 0 || Count(mapping, 8) != 1) { throw new InvalidDataException(); }
        for (int chunk = 0; chunk < Count(chunks, 4); chunk++)
        {
            if (row + 1 < entries && Count(mapping, 20 + row * 12) == chunk + 1) { row++; }
            long position = wide ? I64(chunks, 8 + chunk * 8) : U32(chunks, 8 + chunk * 4);
            int samples = Count(mapping, 12 + row * 12);
            if (position < 0 || samples <= 0 || samples > offsets.Length - sample) { throw new InvalidDataException(); }
            for (int j = 0; j < samples; j++, sample++)
            {
                int length = fixedSize == 0 ? Count(sizes, 12 + sample * 4) : fixedSize;
                if (length is < 1 or > 8192) { throw new InvalidDataException("Invalid AAC packet size."); }
                offsets[sample] = position;
                lengths[sample] = length;
                position = checked(position + length);
            }
        }
        if (sample != offsets.Length) { throw new InvalidDataException("Incomplete AAC chunk table."); }
    }

    private static byte[] ConfigurationBytes(ReadOnlySpan<byte> descriptors)
    {
        // ISO 14496 descriptor lengths use one to four groups of seven bits.
        for (int tag = 3; tag <= 5; tag++)
        {
            if (descriptors[0] != tag) { throw new InvalidDataException("Missing AAC descriptor."); }
            int n = 1;
            int length = 0;
            byte value;
            do
            {
                if (n > 4) { throw new InvalidDataException(); }
                value = descriptors[n++];
                length = (length << 7) | (value & 127);
            }
            while ((value & 128) != 0);
            descriptors = descriptors.Slice(n, length);
            if (tag == 5) { return descriptors.ToArray(); }
            if (tag == 4 && descriptors[0] != 0x40) { throw new NotSupportedException("Expected MPEG-4 audio."); }
            descriptors = descriptors[(tag == 3 ? 3 : 13)..];
        }
        throw new InvalidDataException();
    }
}
