using System.IO.Compression;
using System.Text;

namespace SoloUI.Terminal.Extensions;

internal sealed class ExtensionPackage(string path, IReadOnlyDictionary<string, byte[]> files)
{
    internal string Path { get; } = path;
    internal IReadOnlyDictionary<string, byte[]> Files { get; } = files;

    internal static ExtensionPackage Read(string path, string entry = "index.ts")
    {
        var full = System.IO.Path.GetFullPath(path);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (Directory.Exists(full))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string file in Directory.EnumerateFiles(full, "*", options))
                files.Add(VirtualName(System.IO.Path.GetRelativePath(full, file)), File.ReadAllBytes(file));
        }
        else
        {
            using var zip = ZipFile.OpenRead(full);
            foreach (var member in zip.Entries.Where(member => member.Name.Length != 0))
            {
                using var stream = member.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                files.Add(VirtualName(member.FullName), copy.ToArray());
            }
        }
        if (!files.ContainsKey(entry)) throw new InvalidDataException($"Place {entry} at the package root.");
        return new(full, files);
    }

    internal IReadOnlyDictionary<string, string> ReadSources() => TextFiles(name =>
        (name.EndsWith(".ts", StringComparison.Ordinal) && !name.EndsWith(".d.ts", StringComparison.Ordinal)) ||
        name.EndsWith(".js", StringComparison.Ordinal));

    internal IReadOnlyDictionary<string, string> ReadDeclarations() => TextFiles(name => name.EndsWith(".d.ts", StringComparison.Ordinal));

    internal string? ReadText(string name) => Files.TryGetValue(VirtualName(name), out var bytes) ? Decode(bytes) : null;
    internal byte[]? ReadBytes(string name) => Files.GetValueOrDefault(VirtualName(name));
    internal string? ReadBase64(string name) => ReadBytes(name) is { } bytes ? Convert.ToBase64String(bytes) : null;

    private Dictionary<string, string> TextFiles(Func<string, bool> filter) => Files.Where(file => filter(file.Key))
        .ToDictionary(file => file.Key, file => Decode(file.Value), StringComparer.Ordinal);

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');

    private static string VirtualName(string name)
    {
        string value = name.Replace('\\', '/');
        if (value.Contains(':', StringComparison.Ordinal) || value.Contains('\0', StringComparison.Ordinal) ||
            value.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"Invalid package path '{name}'.");
        return value;
    }
}
