using System.Text;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Session;

internal static class SessionTranscript
{
    internal const int ByteLimit = 16 * 1024 * 1024;
    private const int _rowLimit = 10_000;
    private const int _cellLimit = 2_000_000;
    private const int _columnLimit = 32_768;
    private const int _stringLimit = 256 * 1024;
    private const int _colorLimit = 0x1000100;
    private static readonly UTF8Encoding _utf8 = new(false, true);

    internal static MemoryStream Capture(TerminalScreen screen)
    {
        var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, _utf8, leaveOpen: true);
        writer.Write(1);
        writer.Write(0);
        int count = 0, cells = 0;
        foreach (var row in screen.RetainedPrimaryNewestFirst())
        {
            if (count == _rowLimit || row.Used > _columnLimit || row.Used > _cellLimit - cells) { break; }
            long start = buffer.Position;
            if (!WriteRow(writer, row) || buffer.Position > ByteLimit)
            {
                buffer.SetLength(start);
                break;
            }
            count++;
            cells += row.Used;
        }
        buffer.Position = sizeof(int);
        writer.Write(count);
        buffer.Position = 0;
        return buffer;
    }

    private static bool WriteRow(BinaryWriter writer, TerminalRow row)
    {
        writer.Write7BitEncodedInt(row.Used);
        writer.Write((byte)((row.Wrapped ? 1 : 0) | (row.Continued ? 2 : 0)));
        CellStyle style = default;
        string? link = null, directory = null;
        long start = writer.BaseStream.Position;
        foreach (ref readonly var cell in row.Cells.AsSpan(0, row.Used))
        {
            byte flags = (byte)cell.Width;
            if (cell.Text is { Length: > 0 }) { flags |= 4; }
            if (cell.Style != style) { flags |= 8; }
            if (!string.Equals(cell.Link, link, StringComparison.Ordinal)) { flags |= 16; }
            if (!string.Equals(cell.OutputDirectory, directory, StringComparison.Ordinal)) { flags |= 32; }
            writer.Write(flags);
            if ((flags & 4) != 0 && !WriteString(writer, cell.Text)) { return false; }
            if ((flags & 8) != 0)
            {
                style = cell.Style;
                writer.Write7BitEncodedInt(style.Foreground.Packed);
                writer.Write7BitEncodedInt(style.Background.Packed);
                writer.Write((byte)style.Effects);
                writer.Write((byte)style.Underline.Kind);
                writer.Write7BitEncodedInt(style.Underline.Color.Packed);
            }
            if ((flags & 16) != 0 && !WriteString(writer, link = cell.Link)) { return false; }
            if ((flags & 32) != 0 && !WriteString(writer, directory = cell.OutputDirectory)) { return false; }
            if (writer.BaseStream.Position - start > ByteLimit) { return false; }
        }
        return true;
    }

    private static bool WriteString(BinaryWriter writer, string? text)
    {
        if (text is { } value && _utf8.GetByteCount(value) > _stringLimit) { return false; }
        writer.Write(text ?? "");
        return true;
    }

    internal static IReadOnlyList<TerminalRow> Read(Stream source)
    {
        using var reader = new BinaryReader(source, _utf8, leaveOpen: true);
        if (source.Length > ByteLimit || reader.ReadInt32() != 1) { throw Invalid(); }
        int count = reader.ReadInt32();
        if (count is < 0 or > _rowLimit) { throw Invalid(); }
        // A small on-disk representation can still describe many blank or uniform cells.
        int cellsLeft = _cellLimit;
        var rows = new List<TerminalRow>(count);
        for (int index = 0; index < count; index++)
        {
            int used = reader.Read7BitEncodedInt();
            byte lineFlags = reader.ReadByte();
            if (used is < 0 or > _columnLimit || used > cellsLeft || lineFlags > 3) { throw Invalid(); }
            cellsLeft -= used;
            var row = new TerminalRow(used) { Used = used, Wrapped = (lineFlags & 1) != 0, Continued = (lineFlags & 2) != 0 };
            ReadCells(reader, row);
            rows.Add(row);
        }
        if (source.Position != source.Length) { throw Invalid(); }
        return rows;
    }

    private static void ReadCells(BinaryReader reader, TerminalRow row)
    {
        CellStyle style = default;
        string? link = null, directory = null;
        object? annotation = null;
        bool continuation = false;
        for (int index = 0; index < row.Used; index++)
        {
            byte flags = reader.ReadByte();
            byte width = (byte)(flags & 3);
            if (flags > 63 || width == 3 || continuation && width != 0) { throw Invalid(); }
            string? text = (flags & 4) != 0 ? ReadString(reader) ?? throw Invalid() : continuation ? string.Empty : null;
            continuation = width == 2;
            if (continuation && (text is null || index + 1 >= row.Used)) { throw Invalid(); }
            if ((flags & 8) != 0)
            {
                var foreground = ReadColor(reader);
                var background = ReadColor(reader);
                var effects = (CellEffects)reader.ReadByte();
                var underline = (UnderlineKind)reader.ReadByte();
                if (underline is > UnderlineKind.Dashed) { throw Invalid(); }
                style = new(foreground, background, effects, new(underline, ReadColor(reader)));
            }
            if ((flags & 16) != 0) { link = ReadString(reader); }
            if ((flags & 32) != 0) { directory = ReadString(reader); }
            if ((flags & 56) != 0) { annotation = TerminalCell.Annotate(link, style.Underline, directory); }
            row.Cells[index] = new(text, style, width, annotation, SelectionMarks.None);
        }
    }

    private static TerminalColor ReadColor(BinaryReader reader)
    {
        int value = reader.Read7BitEncodedInt();
        return value is >= 0 and <= _colorLimit ? new(value) : throw Invalid();
    }

    private static string? ReadString(BinaryReader reader)
    {
        int bytes = reader.Read7BitEncodedInt();
        if (bytes is < 0 or > _stringLimit || bytes > reader.BaseStream.Length - reader.BaseStream.Position) { throw Invalid(); }
        return bytes == 0 ? null : _utf8.GetString(reader.ReadBytes(bytes));
    }

    private static InvalidDataException Invalid() => new("The saved terminal output is incomplete or invalid.");
}
