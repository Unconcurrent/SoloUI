using System.IO.Compression;
using System.Text.Json;
using QuickJS.Aot.TypeScript;

namespace SoloUI.Terminal.Extensions;

internal static class PreparedExtensionModules
{
    internal const string FileName = "prepared-modules.zip";
    private const string _manifest = "modules.json";
    private const int _format = 1;

    internal static void Write(string root, string destination)
    {
        var packages = BundledExtension.Discover(root).ToArray();
        if (packages.Length == 0) return;

        using var compiler = new TypeScriptCompiler();
        using var stream = File.Create(destination);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        PreparedExtensionCompiler.Write(archive);
        using var manifest = archive.CreateEntry(_manifest, CompressionLevel.Optimal).Open();
        using var writer = new Utf8JsonWriter(manifest);
        writer.WriteStartObject();
        writer.WriteNumber("format", _format);
        WriteTextMap(writer, "hostDeclarations", ExtensionCompilation.HostDeclarations);
        writer.WriteStartObject("packages");
        foreach (var bundle in packages)
        {
            string entry = ExtensionCompilation.DesktopEntry;
            var package = ExtensionPackage.Read(bundle.Path, entry);
            var input = new ExtensionCompilation(package, entry);
            var modules = input.Compile(compiler);
            writer.WriteStartObject(Path.GetFileName(bundle.Path));
            writer.WriteString("entry", entry);
            WriteTextMap(writer, "sources", input.Sources);
            WriteTextMap(writer, "declarations", input.PackageDeclarations);
            writer.WriteStartArray("outputs");
            foreach (string path in modules.Keys.Order(StringComparer.Ordinal)) writer.WriteStringValue(path);
            writer.WriteEndArray();
            WriteTextMap(writer, "modules", modules);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    internal static IReadOnlyDictionary<string, string>? TryRead(string root, ExtensionCompilation input)
    {
        if (input.Entry != ExtensionCompilation.DesktopEntry ||
            !TerminalExtensions.PackagePaths.Equals(Path.TrimEndingDirectorySeparator(root), Path.GetDirectoryName(input.Path)) ||
            BundledExtension.Read(input.Path) is null)
        {
            return null;
        }

        try
        {
            using var archive = ZipFile.OpenRead(Path.Combine(root, FileName));
            if (archive.GetEntry(_manifest) is not { } manifest) return null;
            using var stream = manifest.Open();
            using var document = JsonDocument.Parse(stream);
            var bundle = document.RootElement;
            if (bundle.GetProperty("format").GetInt32() != _format ||
                !bundle.GetProperty("packages").TryGetProperty(Path.GetFileName(input.Path), out var package) ||
                !package.GetProperty("entry").ValueEquals(input.Entry) ||
                !Matches(package.GetProperty("sources"), input.Sources) ||
                !Matches(package.GetProperty("declarations"), input.PackageDeclarations) ||
                !Matches(bundle.GetProperty("hostDeclarations"), ExtensionCompilation.HostDeclarations))
            {
                return null;
            }

            var modules = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var module in package.GetProperty("modules").EnumerateObject())
            {
                if (module.Value.GetString() is not { } source || !modules.TryAdd(module.Name, source)) return null;
            }
            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var output in package.GetProperty("outputs").EnumerateArray())
            {
                if (output.GetString() is not { } path || !expected.Add(path)) return null;
            }
            return modules.ContainsKey(input.Entry[..^3] + ".js") && expected.SetEquals(modules.Keys) &&
                PreparedExtensionCompiler.Matches(archive) ? modules : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static bool Matches(JsonElement stored, IReadOnlyDictionary<string, string> current)
    {
        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in stored.EnumerateObject())
        {
            string name = member.Name;
            if (!matched.Add(name) || !current.TryGetValue(name, out string? text) || !member.Value.ValueEquals(text))
            {
                return false;
            }
        }
        return matched.Count == current.Count;
    }

    private static void WriteTextMap(Utf8JsonWriter writer, string name, IReadOnlyDictionary<string, string> texts)
    {
        writer.WriteStartObject(name);
        foreach (var (path, text) in texts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteString(path, text);
        }
        writer.WriteEndObject();
    }
}
