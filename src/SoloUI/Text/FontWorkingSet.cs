using System.Runtime.CompilerServices;
using OneFont;

namespace SoloUI.Text;

internal readonly record struct FontMemory(long SourceBytes, long ParsedBytes, long CatalogueBytes, int LiveFaces);

// Weak accounting observes faces still held by layout/glyph caches after the font lookup cache retires them.
internal sealed class FontWorkingSet
{
    private readonly ConditionalWeakTable<byte[], WeakReference<byte[]>> _knownFiles = new();
    private readonly List<WeakReference<byte[]>> _files = [];
    private readonly List<WeakReference<FontFace>> _faces = [];
    private int _newEntries;

    internal void Track(byte[] bytes)
    {
        if (_knownFiles.TryGetValue(bytes, out _)) { return; }
        WeakReference<byte[]> reference = new(bytes);
        _knownFiles.Add(bytes, reference);
        _files.Add(reference);
        PrunePeriodically();
    }

    internal void Track(FontFace face)
    {
        _faces.Add(new(face));
        PrunePeriodically();
    }

    internal FontMemory Measure(long catalogueBytes)
    {
        Sweep();
        long source = 0;
        long parsed = 0;
        int faces = 0;
        foreach (var entry in _files)
        {
            if (entry.TryGetTarget(out var file)) { source += file.LongLength; }
        }
        foreach (var entry in _faces)
        {
            if (entry.TryGetTarget(out var face)) { parsed += face.RetainedParsedBytes; faces++; }
        }

        const int weakReferenceBytes = 40;
        long index = weakReferenceBytes * (long)(_files.Count + _faces.Count) + (8L * (_files.Capacity + _faces.Capacity));
        return new(source, parsed, catalogueBytes + index, faces);
    }

    private void PrunePeriodically()
    {
        if (++_newEntries == 64) { Sweep(); }
    }

    private void Sweep()
    {
        _newEntries = 0;
        _files.RemoveAll(static entry => !entry.TryGetTarget(out _));
        _faces.RemoveAll(static entry => !entry.TryGetTarget(out _));
        if (_files.Count < _files.Capacity / 4) { _files.TrimExcess(); }
        if (_faces.Count < _faces.Capacity / 4) { _faces.TrimExcess(); }
    }
}
