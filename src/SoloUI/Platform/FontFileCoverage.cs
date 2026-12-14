using OneFont;
using OneFont.Fonts;

namespace SoloUI.Platform;

// A shared cmap may live independently of any parsed face or full font payload.
internal sealed class FontFileCoverage(int maximumFaces = 512, int maximumCatalogueBytes = 8 * 1024 * 1024)
{
    private const int _maximumTableBytes = 512 * 1024;
    private const int _mapOverhead = 96;
    private readonly Dictionary<SystemFontFace, LinkedListNode<FaceMap>> _maps = [];
    private readonly LinkedList<FaceMap> _order = new();
    private readonly Dictionary<TableKey, SharedTable> _tables = [];
    private int _retainedMaps;

    internal long RetainedBytes => _retainedMaps + (48L * _maps.EnsureCapacity(0)) + (48L * _tables.EnsureCapacity(0))
        + (56L * _order.Count);

    internal FontFileFace GetFace(SystemFontFace face)
    {
        if (_maps.TryGetValue(face, out var previous))
        {
            if (_order.First != previous)
            {
                _order.Remove(previous);
                _order.AddFirst(previous);
            }
            return new(previous.Value.Rejected, previous.Value.Table?.Coverage);
        }

        // Native coverage is owned by discovery and never retained through this fallback catalogue.
        face = face with { Coverage = null };
        var (rejected, table) = Read(face);
        if (table is not null) { table.Owners++; }
        _maps.Add(face, _order.AddFirst(new FaceMap(face, rejected, table)));
        while (_maps.Count > maximumFaces || _retainedMaps > maximumCatalogueBytes)
        {
            var retired = (_order.Last ?? throw new InvalidOperationException("Missing retained coverage.")).Value;
            _order.RemoveLast();
            _maps.Remove(retired.Face);
            if (retired.Table is { } unused && --unused.Owners == 0)
            {
                _tables.Remove(unused.Key);
                _retainedMaps -= unused.Bytes;
            }
        }
        return new(rejected, table?.Coverage);
    }

    private (bool Rejected, SharedTable? Table) Read(SystemFontFace face)
    {
        try
        {
            using var stream = new FileStream(face.Path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            if (stream.Length > int.MaxValue || !FontFile.ProbeFace(stream, face.FaceIndex, _maximumTableBytes, out var cmap))
            {
                return (true, null);
            }
            if (cmap is not { } range) { return default; }
            var key = new TableKey(face.Path, range);
            if (_tables.TryGetValue(key, out var existing)) { return (false, existing); }
            if (range.Length > maximumCatalogueBytes - _mapOverhead) { return default; }
            if (FontCoverage.FromOwnedTable(range.Read(stream)) is not { } coverage) { return (true, null); }
            var table = new SharedTable(key, coverage, (int)range.Length + _mapOverhead);
            _tables.Add(key, table);
            _retainedMaps += table.Bytes;
            return (false, table);
        }
        catch (Exception error) when (error is EndOfStreamException or FontFormatException)
        {
            return (true, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return default; }
    }

    private readonly record struct FaceMap(SystemFontFace Face, bool Rejected, SharedTable? Table);
    private readonly record struct TableKey(string Path, FontFile.TableRange Range);

    private sealed class SharedTable(TableKey key, FontCoverage coverage, int bytes)
    {
        internal TableKey Key { get; } = key;
        internal FontCoverage Coverage { get; } = coverage;
        internal int Bytes { get; } = bytes;
        internal int Owners { get; set; }
    }
}

internal readonly record struct FontFileFace(bool Rejected, FontCoverage? Coverage);
