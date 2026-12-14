using OneFont;
using OneFont.Fonts;

namespace SoloUI.Platform;

internal sealed class FontCoverage
{
    private CmapTable? _map;

    private FontCoverage(CmapTable map) => _map = map;

    internal static FontCoverage? Copy(ReadOnlySpan<byte> table) => FromOwnedTable(table.ToArray());

    internal static FontCoverage? FromOwnedTable(byte[] table)
    {
        try
        {
            // Use the same subtable selection and symbol remapping as a face loaded by OneFont.
            return CmapTable.Create(table) is { } map ? new(map) : null;
        }
        catch (FontFormatException)
        {
            return null;
        }
    }

    internal bool MayContain(int scalar)
    {
        if (_map is not { } map) { return true; }
        try
        {
            return map.Lookup(scalar) != 0;
        }
        catch (FontFormatException)
        {
            // Let managed loading validate the face; a corrupt lookup is no evidence of absence.
            _map = null;
            return true;
        }
    }
}
