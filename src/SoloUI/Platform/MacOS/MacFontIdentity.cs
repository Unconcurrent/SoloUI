using OneFont;
using OneFont.Fonts;

namespace SoloUI.Platform.MacOS;

internal static class MacFontIdentity
{
    private const int _metadataBudget = 2 * 1024 * 1024;
    private const int _collectionHeaderBytes = 12 + 4 * FontFile.MaxFacesPerCollection;

    internal static Aliases Read(string path)
    {
        var aliases = new Aliases();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            var header = new byte[Math.Min(stream.Length, _collectionHeaderBytes)];
            stream.ReadExactly(header);
            int count = FontFile.CountFaces(header);
            int remaining = _metadataBudget;
            for (int index = 0; index < count && remaining > 0; index++)
            {
                byte[]? names = ReadTable(stream, index, Be.Tag("name"), ref remaining);
                if (names is null) { continue; }
                var face = new Alias(index, UsesDefaultMetrics: true);
                string? family = NameTable.Get(names, NameTable.TypographicFamily) ?? NameTable.Get(names, NameTable.Family);
                string? style = NameTable.Get(names, NameTable.TypographicSubfamily) ?? NameTable.Get(names, NameTable.Subfamily);
                aliases.AddName(NameTable.Get(names, NameTable.PostScriptName), face);
                aliases.AddStyle(family, style, face);
                if (ReadTable(stream, index, Be.Tag("fvar"), ref remaining) is { } variations)
                {
                    AddNamedInstances(aliases, index, family, names, variations);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FontFormatException)
        {
            return new Aliases();
        }
        return aliases;
    }

    private static byte[]? ReadTable(Stream stream, int index, uint tag, ref int remaining)
    {
        if (FontFile.LocateTable(stream, index, tag, remaining) is not { } range) { return null; }
        remaining -= (int)range.Length;
        return range.Read(stream);
    }

    private static void AddNamedInstances(Aliases aliases, int index, string? family,
        ReadOnlyMemory<byte> names, ReadOnlySpan<byte> variations)
    {
        if (variations.Length < 16 || Be.U32(variations, 0) != 0x00010000) { return; }
        int axesBegin = Be.U16(variations, 4);
        int axisCount = Be.U16(variations, 8);
        int axisSize = Be.U16(variations, 10);
        int count = Be.U16(variations, 12);
        int size = Be.U16(variations, 14);
        int coordinatesSize = axisCount * 4;
        long instancesBegin = axesBegin + (long)axisCount * axisSize;
        if (axesBegin < 16 || axisCount == 0 || axisSize < 20 || size < 4 + coordinatesSize ||
            instancesBegin + (long)count * size > variations.Length) { return; }

        for (int instance = 0; instance < count; instance++)
        {
            int offset = (int)instancesBegin + instance * size;
            int style = Be.U16(variations, offset);
            bool defaults = IsDefaultInstance(variations, axesBegin, axisCount, axisSize, offset + 4);
            var alias = new Alias(index, defaults);
            aliases.AddStyle(family, NameTable.Get(names, style), alias);
            if (size >= 6 + coordinatesSize)
            {
                int name = Be.U16(variations, offset + 4 + coordinatesSize);
                if (name != ushort.MaxValue) { aliases.AddName(NameTable.Get(names, name), alias); }
            }
        }
    }

    private static bool IsDefaultInstance(ReadOnlySpan<byte> variations, int axesBegin, int axisCount,
        int axisSize, int coordinates)
    {
        for (int axis = 0; axis < axisCount; axis++)
        {
            if (Be.U32(variations, axesBegin + axis * axisSize + 8) != Be.U32(variations, coordinates + axis * 4))
            {
                return false;
            }
        }
        return true;
    }

    internal sealed class Aliases
    {
        private readonly Dictionary<string, Alias> _names = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Family, string Style), Alias> _styles = new();

        internal bool TryName(string? name, out Alias alias)
        {
            alias = default;
            return name is not null && _names.TryGetValue(name, out alias);
        }

        internal bool TryStyle(string? family, string? style, out Alias alias)
        {
            alias = default;
            return family is not null && style is not null && _styles.TryGetValue((family, style), out alias);
        }

        internal void AddName(string? name, Alias alias)
        {
            if (!string.IsNullOrEmpty(name)) { Add(_names, name, alias); }
        }

        internal void AddStyle(string? family, string? style, Alias alias)
        {
            if (!string.IsNullOrEmpty(family) && !string.IsNullOrEmpty(style))
            {
                Add(_styles, (family, style), alias);
            }
        }

        private static void Add<TKey>(Dictionary<TKey, Alias> aliases, TKey key, Alias alias) where TKey : notnull
        {
            if (!aliases.TryAdd(key, alias) && aliases[key] != alias)
            {
                aliases[key] = new(-1, UsesDefaultMetrics: false);
            }
        }
    }

    internal readonly record struct Alias(int FaceIndex, bool UsesDefaultMetrics);
}
