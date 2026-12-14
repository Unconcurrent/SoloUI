using System.Buffers.Binary;
using System.IO.Compression;

namespace SoloUI.Drawing;

public sealed partial class Bitmap
{
    private static readonly uint[] _pngCrcTable = CreatePngCrcTable();

    /// <summary>Writes the current pixels as an RGBA PNG and leaves the stream open.</summary>
    public void SavePng(Stream png)
    {
        ArgumentNullException.ThrowIfNull(png);
        VerifyAlive();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 8;
        header[9] = 6;
        WriteChunk(png, "IHDR"u8, header);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + Width * 4];
            var pixels = Pixels;
            for (int y = 0; y < Height; y++)
            {
                int offset = y * Stride;
                for (int x = 1; x < row.Length; x += 4)
                {
                    byte alpha = pixels[offset + 3];
                    row[x] = PixelOperations.Straight(pixels[offset + 2], alpha);
                    row[x + 1] = PixelOperations.Straight(pixels[offset + 1], alpha);
                    row[x + 2] = PixelOperations.Straight(pixels[offset], alpha);
                    row[x + 3] = alpha;
                    offset += 4;
                }
                zlib.Write(row);
            }
        }
        WriteChunk(png, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(png, "IEND"u8, []);
    }

    private static void WriteChunk(Stream png, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        png.Write(word);
        png.Write(type);
        png.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type) { crc = _pngCrcTable[(byte)(crc ^ value)] ^ (crc >> 8); }
        foreach (byte value in data) { crc = _pngCrcTable[(byte)(crc ^ value)] ^ (crc >> 8); }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        png.Write(word);
    }

    private static uint[] CreatePngCrcTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint value = index;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xedb88320u);
            }
            table[index] = value;
        }
        return table;
    }
}
