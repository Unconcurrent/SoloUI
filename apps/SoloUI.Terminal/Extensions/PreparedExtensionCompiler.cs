using System.Buffers;
using System.IO.Compression;
using QuickJS.Aot.TypeScript;

namespace SoloUI.Terminal.Extensions;

internal static class PreparedExtensionCompiler
{
    private const string _prefix = "compiler/";
    private const int _bufferSize = 32 * 1024;
    private static readonly System.Reflection.Assembly _assembly = typeof(TypeScriptCompiler).Assembly;
    private static readonly string[] _resources = _assembly.GetManifestResourceNames().Order(StringComparer.Ordinal).ToArray();

    internal static void Write(ZipArchive archive)
    {
        foreach (string resource in _resources)
        {
            using var source = ReadResource(resource);
            using var entry = archive.CreateEntry(_prefix + resource, CompressionLevel.Optimal).Open();
            source.CopyTo(entry);
        }
    }

    internal static bool Matches(ZipArchive archive)
    {
        if (archive.Entries.Count != _resources.Length + 1) return false;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(2 * _bufferSize);
        try
        {
            foreach (string resource in _resources)
            {
                using var source = ReadResource(resource);
                var entry = archive.GetEntry(_prefix + resource);
                if (entry is null || entry.Length != source.Length) return false;
                using var stored = entry.Open();
                if (!SameContents(source, stored, buffer)) return false;
            }
            return true;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static bool SameContents(Stream source, Stream stored, Span<byte> buffer)
    {
        var expected = buffer[.._bufferSize];
        var observed = buffer.Slice(_bufferSize, _bufferSize);
        int count;
        while ((count = source.Read(expected)) != 0)
        {
            stored.ReadExactly(observed[..count]);
            if (!expected[..count].SequenceEqual(observed[..count])) return false;
        }
        return stored.ReadByte() == -1;
    }

    private static Stream ReadResource(string resource) => _assembly.GetManifestResourceStream(resource) ??
        throw new InvalidOperationException($"Missing TypeScript resource '{resource}'.");
}
