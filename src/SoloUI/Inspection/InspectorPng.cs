using System.Buffers.Binary;
using System.IO.Compression;

namespace SoloUI.Inspection;

internal static class InspectorPng
{
    internal static byte[] Encode(int width, int height, ReadOnlySpan<byte> bgra)
    {
        using var output = new MemoryStream();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        Chunk(output, "IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[checked(width * 4 + 1)];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int source = (y * width + x) * 4;
                    int destination = x * 4 + 1;
                    byte alpha = bgra[source + 3];
                    row[destination] = Straight(bgra[source + 2], alpha);
                    row[destination + 1] = Straight(bgra[source + 1], alpha);
                    row[destination + 2] = Straight(bgra[source], alpha);
                    row[destination + 3] = alpha;
                }
                zlib.Write(row);
            }
        }
        Chunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
        Chunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static byte Straight(byte value, byte alpha) => alpha == 0 ? (byte)0 : (byte)((value * 255 + alpha / 2) / alpha);

    private static void Chunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, bytes.Length);
        output.Write(number);
        output.Write(type);
        output.Write(bytes);
        uint crc = Update(Update(uint.MaxValue, type), bytes);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number);
    }

    private static uint Update(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) { crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u); }
        }
        return crc;
    }
}
