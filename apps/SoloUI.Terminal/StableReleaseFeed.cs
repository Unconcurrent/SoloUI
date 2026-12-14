using System.Text.Json;

namespace SoloUI.Terminal;

internal sealed record StableRelease(Version Version, Uri Artifact, long SizeBytes);
internal sealed record ReleaseTarget(string Platform, string Architecture, string Runtime)
{
    internal string ArtifactName => Platform == "windows" ? StableReleaseFeed.SetupName : "soloterm-update.zip";
    internal string PathFor(Version version) => $"/releases/{Platform}-{Architecture}/{version}/{ArtifactName}";
}

internal sealed class StableReleaseFeed(HttpClient transport, Uri origin)
{
    internal static readonly Uri OfficialOrigin = new("https://soloterm.seriousbit.com");
    internal const string SetupName = "SoloTerm-Setup-x64.exe";
    private const int _manifestLimit = 64 * 1024;
    private const int _artifactLimit = 256 * 1024 * 1024;

    internal Task<StableRelease?> FindWindowsReleaseAsync(CancellationToken cancellationToken) =>
        FindReleaseAsync(new("windows", "x64", "native-aot"), cancellationToken);

    internal async Task<StableRelease?> FindReleaseAsync(ReleaseTarget target, CancellationToken cancellationToken)
    {
        using var response = await transport.GetAsync(new Uri(origin, "/updates/stable.json"),
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        await CopyBoundedAsync(source, bytes, _manifestLimit, null, cancellationToken).ConfigureAwait(false);
        bytes.Position = 0;
        using var document = await JsonDocument.ParseAsync(bytes, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int number) || number != 1 ||
            !root.TryGetProperty("releases", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The SoloTerm release list uses an unsupported format.");
        }

        StableRelease? latest = null;
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || ReadString(entry, "platform") != target.Platform ||
                ReadString(entry, "architecture") != target.Architecture ||
                !MatchesRuntime(entry, target) ||
                !TryReadVersion(ReadString(entry, "version"), out var version) ||
                !entry.TryGetProperty("sizeBytes", out var size) || size.ValueKind != JsonValueKind.Number ||
                !size.TryGetInt64(out long length) || length <= 0 || length > _artifactLimit)
            {
                continue;
            }

            string path = target.PathFor(version);
            if (ReadString(entry, "path") != path || (latest is not null && version < latest.Version)) { continue; }
            if (latest is not null && version == latest.Version)
            {
                if (latest.SizeBytes != length) { throw new InvalidDataException("The release has conflicting download sizes."); }
                continue;
            }
            latest = new(version, new Uri(origin, path), length);
        }

        return latest;
    }

    internal async Task DownloadAsync(StableRelease release, Stream destination, Action<long>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await transport.GetAsync(release.Artifact, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != release.SizeBytes)
        {
            throw new InvalidDataException("The download size does not match the release listing.");
        }
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        long received = await CopyBoundedAsync(source, destination, release.SizeBytes, progress, cancellationToken)
            .ConfigureAwait(false);
        if (received != release.SizeBytes) { throw new InvalidDataException("The download ended before the installer was complete."); }
    }

    internal static bool TryReadVersion(string? text, out Version version)
    {
        if (Version.TryParse(text, out var parsed) && parsed.Build >= 0 && parsed.Revision < 0 &&
            string.Equals(text, parsed.ToString(3), StringComparison.Ordinal))
        {
            version = parsed;
            return true;
        }
        version = new(0, 0, 0);
        return false;
    }

    private static bool MatchesRuntime(JsonElement entry, ReleaseTarget target) =>
        ReadString(entry, "runtime") is { } runtime && (runtime == "paired" || runtime == target.Runtime);

    private static string? ReadString(JsonElement entry, string property) =>
        entry.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<long> CopyBoundedAsync(Stream source, Stream destination, long limit, Action<long>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[32 * 1024];
        long total = 0;
        long lastReported = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) { return total; }
            total += read;
            if (total > limit) { throw new InvalidDataException("The response exceeded the expected download size."); }
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            if (progress is not null && (total == limit || total - lastReported >= 1024 * 1024))
            {
                progress(total);
                lastReported = total;
            }
        }
    }
}
