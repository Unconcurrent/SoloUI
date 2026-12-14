using System.Buffers.Binary;

namespace OneFont.Fonts;

// The version-zero portion of COLR indexes solid outline layers in bottom-to-top order.
internal sealed class ColorGlyphTable
{
    private readonly ReadOnlyMemory<byte> _records;
    private readonly ReadOnlyMemory<byte> _layers;
    private readonly ReadOnlyMemory<byte> _palette;

    private ColorGlyphTable(ReadOnlyMemory<byte> records, ReadOnlyMemory<byte> layers, ReadOnlyMemory<byte> palette)
    {
        _records = records;
        _layers = layers;
        _palette = palette;
    }

    internal static ColorGlyphTable? Read(ReadOnlyMemory<byte> color, ReadOnlyMemory<byte> palette)
    {
        var colr = color.Span;
        var cpal = palette.Span;
        if (colr.Length < 14 || cpal.Length < 14 || U16(colr) > 1 || U16(cpal) > 1 || U16(cpal[4..]) == 0) { return null; }
        int entries = U16(cpal[2..]);
        int paletteStart = U16(cpal[12..]);
        if (entries > U16(cpal[6..]) - paletteStart ||
            !ReadRange(color, U32(colr[4..]), U16(colr[2..]) * 6, out var records) ||
            !ReadRange(color, U32(colr[8..]), U16(colr[12..]) * 4, out var layers) ||
            !ReadRange(palette, (ulong)U32(cpal[8..]) + (uint)(paletteStart * 4), entries * 4, out var colors)) { return null; }
        return records.IsEmpty ? null : new(records, layers, colors);
    }

    internal GlyphLayers GetLayers(int glyph, int glyphCount)
    {
        var records = _records.Span;
        int left = 0;
        int right = records.Length / 6 - 1;
        while (left <= right)
        {
            int middle = (left + right) / 2;
            var record = records.Slice(middle * 6, 6);
            int id = U16(record);
            if (id < glyph) { left = middle + 1; continue; }
            if (id > glyph) { right = middle - 1; continue; }

            int offset = U16(record[2..]) * 4;
            int count = U16(record[4..]);
            // Keep optional glyph expansion bounded, and use the ordinary outline for a malformed record.
            if (count is 0 or > 256 || offset + count * 4 > _layers.Length) { return default; }
            var layers = _layers.Span.Slice(offset, count * 4);
            for (int i = 0; i < layers.Length; i += 4)
            {
                int index = U16(layers[(i + 2)..]);
                if (U16(layers[i..]) >= glyphCount || index != ushort.MaxValue && index >= _palette.Length / 4) { return default; }
            }
            return new(layers, _palette.Span);
        }
        return default;
    }

    private static bool ReadRange(ReadOnlyMemory<byte> table, ulong offset, int size, out ReadOnlyMemory<byte> range)
    {
        range = default;
        if (offset + (uint)size > (uint)table.Length) { return false; }
        range = table.Slice((int)offset, size);
        return true;
    }

    private static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);
    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32BigEndian(bytes);

    internal readonly ref struct GlyphLayers
    {
        private readonly ReadOnlySpan<byte> _layers;
        private readonly ReadOnlySpan<byte> _palette;

        internal GlyphLayers(ReadOnlySpan<byte> layers, ReadOnlySpan<byte> palette)
        {
            _layers = layers;
            _palette = palette;
        }

        internal int Count => _layers.Length / 4;

        internal GlyphLayer this[int index]
        {
            get
            {
                var record = _layers.Slice(index * 4, 4);
                int paletteIndex = U16(record[2..]);
                int? argb = paletteIndex == ushort.MaxValue
                    ? null : BinaryPrimitives.ReadInt32LittleEndian(_palette[(paletteIndex * 4)..]);
                return new(U16(record), argb);
            }
        }
    }

    internal readonly record struct GlyphLayer(int GlyphId, int? Argb);
}
