using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SoloUI.Export;

internal sealed class PdfObjects
{
    private readonly List<byte[]> _objects = [];

    internal int Reserve()
    {
        _objects.Add([]);
        return _objects.Count;
    }

    internal int Add(string body)
    {
        int id = Reserve();
        Set(id, body);
        return id;
    }

    internal void Set(int id, string body) => _objects[id - 1] = Encoding.ASCII.GetBytes(body);

    internal int Stream(string dictionary, ReadOnlySpan<byte> bytes)
    {
        using var compressed = new MemoryStream();
        using (var deflate = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(bytes);
        }
        using var body = new MemoryStream();
        Write(body, FormattableString.Invariant($"<< {dictionary} /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n"));
        compressed.Position = 0;
        compressed.CopyTo(body);
        Write(body, "\nendstream");
        _objects.Add(body.ToArray());
        return _objects.Count;
    }

    internal async ValueTask<long> WriteAsync(Stream destination, int catalogue, CancellationToken cancellationToken,
        CancellationToken outputLifetime)
    {
        byte[] header = [.. "%PDF-1.7\n%"u8, 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n'];
        await WriteBlock(header);
        long cursor = header.Length;
        var offsets = new long[_objects.Count];
        for (int i = 0; i < _objects.Count; i++)
        {
            byte[] start = Encoding.ASCII.GetBytes(FormattableString.Invariant($"{i + 1} 0 obj\n"));
            byte[] end = "\nendobj\n"u8.ToArray();
            offsets[i] = cursor;
            await WriteBlock(start);
            await WriteBlock(_objects[i]);
            await WriteBlock(end);
            cursor += start.Length + (long)_objects[i].Length + end.Length;
        }
        var trailer = new StringBuilder();
        trailer.Append(CultureInfo.InvariantCulture, $"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets)
        {
            trailer.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        }
        trailer.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {_objects.Count + 1} /Root {catalogue} 0 R >>\nstartxref\n{cursor}\n%%EOF\n");
        byte[] ending = Encoding.ASCII.GetBytes(trailer.ToString());
        await WriteBlock(ending);
        outputLifetime.ThrowIfCancellationRequested();
        return cursor + ending.Length;

        ValueTask WriteBlock(ReadOnlyMemory<byte> bytes)
        {
            // The stream keeps custody of an issued write. Shutdown prevents starting a subsequent write.
            outputLifetime.ThrowIfCancellationRequested();
            return destination.WriteAsync(bytes, cancellationToken);
        }
    }

    private static void Write(Stream stream, string value) => stream.Write(Encoding.ASCII.GetBytes(value));

    internal static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    internal static string Unicode(ReadOnlySpan<char> text, bool bom = false)
    {
        var hex = new StringBuilder(text.Length * 4 + (bom ? 4 : 0));
        if (bom) { hex.Append("FEFF"); }
        foreach (char unit in text) { hex.Append(CultureInfo.InvariantCulture, $"{(int)unit:X4}"); }
        return hex.ToString();
    }
}
