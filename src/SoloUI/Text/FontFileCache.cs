using OneFont;
using SoloUI.Platform;

namespace SoloUI.Text;

internal sealed class FontFileCache(Func<string, byte[]> readFile, FontWorkingSet? workingSet = null,
    int maximumFiles = 64, long maximumSourceBytes = 64L * 1024 * 1024, FontFileCoverage? coverage = null)
{
    private readonly Dictionary<string, LinkedListNode<SourceFile>> _files = new(StringComparer.Ordinal);
    private readonly LinkedList<SourceFile> _fileOrder = new();
    private readonly FontLookupCache<SystemFontFace, FontFace?> _faces = new(32, 8L * 1024 * 1024);
    private readonly FontLookupCache<SystemFontFace, bool> _badFaces = new(256, 512L * 1024);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FontFace, Descriptor> _origins = new();
    private long _fileBytes;
    private long _fileCatalogueBytes;

    internal long CatalogueBytes
    {
        get
        {
            long bytes = _fileCatalogueBytes + (48L * (_files.EnsureCapacity(0) - _files.Count))
                + _faces.RetainedBytes + _badFaces.RetainedBytes;
            // A borrowed face retains the origin used to reject it, even after its lookup was retired.
            foreach (var entry in _origins) { bytes += PathBytes(entry.Value.Value.Path); }
            return bytes;
        }
    }

    internal FontFace? GetFace(SystemFontFace descriptor)
    {
        // Candidate coverage is owned by discovery and need not outlive the candidate list in file and face caches.
        descriptor = descriptor with { Coverage = null };
        if (_badFaces.TryGetValue(descriptor, out _)) { return null; }
        if (_faces.TryGetValue(descriptor, out FontFace? face))
        {
            Touch(_files[descriptor.Path]);
            return face;
        }
        if (coverage?.GetFace(descriptor).Rejected == true) { return null; }
        byte[]? data = GetData(descriptor.Path);
        if (data is not null)
        {
            try { face = FontFace.Load(data, descriptor.FaceIndex); }
            catch (FontFormatException) { face = null; }
            catch (ArgumentOutOfRangeException) { face = null; }
        }

        long weight = PathBytes(descriptor.Path);
        if (face is not null)
        {
            workingSet?.Track(face);
            _origins.Add(face, new(descriptor));
        }
        // An oversized file can be used by the immediate caller. A cached face would otherwise pin its uncached payload.
        if (_files.ContainsKey(descriptor.Path))
        {
            _faces.Store(descriptor, face, weight, face?.RetainedParsedBytes ?? 0);
        }
        return face;
    }

    internal void Reject(FontFace face)
    {
        if (_origins.TryGetValue(face, out var origin))
        {
            var descriptor = origin.Value;
            _badFaces.Store(descriptor, true, PathBytes(descriptor.Path));
        }
    }

    private byte[]? GetData(string path)
    {
        if (_files.TryGetValue(path, out var cached))
        {
            Touch(cached);
            return cached.Value.Data;
        }
        byte[]? data;
        try { data = readFile(path); }
        catch (IOException) { data = null; }
        catch (UnauthorizedAccessException) { data = null; }
        if (data is not null) { workingSet?.Track(data); }
        var file = new SourceFile(path, data);
        if (maximumFiles <= 0 || file.Bytes > maximumSourceBytes) { return data; }
        while (_files.Count >= maximumFiles || _fileBytes > maximumSourceBytes - file.Bytes)
        {
            var retired = (_fileOrder.Last ?? throw new InvalidOperationException("Missing retained font file.")).Value;
            _fileOrder.RemoveLast();
            _files.Remove(retired.Path);
            _fileBytes -= retired.Bytes;
            _fileCatalogueBytes -= retired.MetadataBytes;
            _faces.RemoveWhere(retired.Path, static (face, path) => face.Path == path);
        }
        _files.Add(path, _fileOrder.AddFirst(file));
        _fileBytes += file.Bytes;
        _fileCatalogueBytes += file.MetadataBytes;
        return data;
    }

    private void Touch(LinkedListNode<SourceFile> file)
    {
        if (_fileOrder.First == file) { return; }
        _fileOrder.Remove(file);
        _fileOrder.AddFirst(file);
    }

    private static long PathBytes(string path) => 96 + (2L * path.Length);

    private readonly record struct SourceFile(string Path, byte[]? Data)
    {
        internal long MetadataBytes => PathBytes(Path) + 56;
        internal long Bytes => MetadataBytes + (Data?.LongLength ?? 0);
    }

    private sealed record Descriptor(SystemFontFace Value);
}
