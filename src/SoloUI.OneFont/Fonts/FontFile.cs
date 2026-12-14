namespace OneFont.Fonts;

/// <summary>
/// Reads the container around the tables: a plain sfnt (TrueType or OpenType), or a TrueType Collection. 
/// The result is one table map per face; nothing here interprets the tables.
/// </summary>
internal static class FontFile
{
    public const int MaxFacesPerCollection = 256;
    public const int MaxTablesPerFace = 256;
    public const int MaxTableBytes = 128 << 20;

    private const uint _tagTtcf = 0x74746366;
    private const uint _tagOtto = 0x4F54544F;
    private const uint _tagTrue = 0x74727565;
    private const uint _tagTyp1 = 0x74797031;

    /// <summary>Gives the number of faces in the file: 1 for a plain sfnt, the header count for a collection.</summary>
    public static int CountFaces(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return CountFacesFromHeader(data, data.Length);
    }

    private static int CountFacesFromHeader(ReadOnlySpan<byte> header, long length)
    {
        if (header.Length < 12)
        {
            throw new FontFormatException("The data is too short to be a font.");
        }

        if (Be.U32(header, 0) != _tagTtcf)
        {
            return 1;
        }

        // TTC header: tag, version, numFonts, offsets[numFonts].
        uint count = Be.U32(header, 8);
        if (count == 0 || count > MaxFacesPerCollection || 12L + (4L * count) > length)
        {
            throw new FontFormatException("The font collection header is invalid.");
        }

        return (int)count;
    }

    /// <summary>Locates the specified table of a seekable sfnt or collection, within the caller's byte budget.</summary>
    internal static TableRange? LocateTable(Stream stream, int index, uint wanted, int maximumBytes)
    {
        Span<byte> records = stackalloc byte[16 * MaxTablesPerFace];
        if (!ReadDirectory(stream, index, records, out int written)) { return null; }
        long length = stream.Length;
        for (int offset = 0; offset < written; offset += 16)
        {
            var entry = ReadEntry(records, offset);
            if (entry.Tag == wanted && entry.Fits(length))
            {
                return entry.Length <= maximumBytes ? new(entry.Offset, entry.Length) : null;
            }
        }
        return null;
    }

    // Reject faces that the renderer cannot use before their full source is read.
    internal static bool ProbeFace(Stream stream, int index, int maximumCmapBytes, out TableRange? cmap)
    {
        Span<byte> records = stackalloc byte[16 * MaxTablesPerFace];
        cmap = null;
        if (!ReadDirectory(stream, index, records, out int written)) { return false; }
        long length = stream.Length;
        bool hasCmap = false;
        bool cff = false, cff2 = false, glyf = false, loca = false;
        for (int offset = 0; offset < written; offset += 16)
        {
            var entry = ReadEntry(records, offset);
            if (!entry.Fits(length)) { continue; }
            if (entry.Tag == Be.Tag("cmap") && !hasCmap)
            {
                hasCmap = true;
                if (entry.Length <= maximumCmapBytes) { cmap = new(entry.Offset, entry.Length); }
            }
            else if (entry.Tag == Be.Tag("CFF ")) { cff = true; }
            else if (entry.Tag == Be.Tag("CFF2")) { cff2 = true; }
            else if (entry.Tag == Be.Tag("glyf")) { glyf = true; }
            else if (entry.Tag == Be.Tag("loca")) { loca = true; }
        }
        return hasCmap && (cff || !cff2 && glyf && loca);
    }

    private static bool ReadDirectory(Stream stream, int index, Span<byte> records, out int written)
    {
        long length = stream.Length;
        written = 0;
        Span<byte> header = stackalloc byte[12];
        stream.Position = 0;
        stream.ReadExactly(header);
        int count = CountFacesFromHeader(header, length);
        if ((uint)index >= (uint)count) { return false; }

        uint offset = 0;
        if (Be.U32(header, 0) == _tagTtcf)
        {
            stream.Position = 12 + (4 * index);
            stream.ReadExactly(header[..4]);
            offset = Be.U32(header, 0);
            if (offset > length - header.Length) { throw Be.Truncated(); }
            stream.Position = offset;
            stream.ReadExactly(header);
        }

        int numTables = ReadTableCount(header, length - offset);
        written = 16 * numTables;
        stream.ReadExactly(records[..written]);
        return true;
    }

    /// <summary>Parses one face of the file; <paramref name="index"/> must be below <see cref="CountFaces"/>.</summary>
    public static FontData ParseFace(byte[] data, int index)
    {
        int count = CountFaces(data);
        if ((uint)index >= (uint)count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "The face index is outside the font file.");
        }

        if (Be.U32(data, 0) != _tagTtcf)
        {
            return FontData.Create(ReadSfntDirectory(data, 0));
        }

        return FontData.Create(ReadSfntDirectory(data, Be.U32(data, 12 + (4 * index))));
    }

    /// <summary>Parses every face in the file.</summary>
    public static List<FontData> Parse(byte[] data)
    {
        int count = CountFaces(data);
        var faces = new List<FontData>(count);
        for (int i = 0; i < count; i++)
        {
            faces.Add(ParseFace(data, i));
        }

        return faces;
    }

    private static Dictionary<uint, ReadOnlyMemory<byte>> ReadSfntDirectory(byte[] data, uint offset)
    {
        if (offset > data.Length - 12L)
        {
            throw Be.Truncated();
        }

        int o = (int)offset;
        int numTables = ReadTableCount(data.AsSpan(o, 12), data.Length - o);
        var tables = new Dictionary<uint, ReadOnlyMemory<byte>>(numTables);
        for (int i = 0; i < numTables; i++)
        {
            var entry = ReadEntry(data, o + 12 + (16 * i));
            // A table outside the file is ignored. A missing required table is reported by FontData.
            if (!entry.Fits(data.Length)) { continue; }
            tables.TryAdd(entry.Tag, new ReadOnlyMemory<byte>(data, (int)entry.Offset, (int)entry.Length));
        }
        return tables;
    }

    private static int ReadTableCount(ReadOnlySpan<byte> header, long available)
    {
        uint version = Be.U32(header, 0);
        if (version != 0x00010000 && version != _tagOtto && version != _tagTrue && version != _tagTyp1)
        {
            throw new FontFormatException("Not an sfnt font: unknown version tag.");
        }

        int numTables = Be.U16(header, 4);
        if (numTables == 0 || numTables > MaxTablesPerFace || 12L + (16L * numTables) > available)
        {
            throw new FontFormatException("The table directory is invalid.");
        }

        return numTables;
    }

    private static TableEntry ReadEntry(ReadOnlySpan<byte> directory, int offset)
        => new(Be.U32(directory, offset), Be.U32(directory, offset + 8), Be.U32(directory, offset + 12));

    private readonly record struct TableEntry(uint Tag, uint Offset, uint Length)
    {
        internal bool Fits(long size) => Offset <= size && Length <= size - Offset;
    }

    internal readonly record struct TableRange(uint Offset, uint Length)
    {
        internal byte[] Read(Stream stream)
        {
            byte[] bytes = new byte[checked((int)Length)];
            stream.Position = Offset;
            stream.ReadExactly(bytes);
            return bytes;
        }
    }
}

