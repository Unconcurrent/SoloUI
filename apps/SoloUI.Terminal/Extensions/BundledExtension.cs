using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed record BundledExtension(string Path, string Title)
{
    internal static IEnumerable<BundledExtension> Discover(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (string path in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            if (Read(path) is { } package) yield return package;
        }
    }

    internal static BundledExtension? Read(string path)
    {
        string manifest = System.IO.Path.Combine(path, "extension.json");
        if (!File.Exists(manifest)) return null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(manifest));
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("title", out var title) &&
                title.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(title.GetString())
                ? new(path, title.GetString()!) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
