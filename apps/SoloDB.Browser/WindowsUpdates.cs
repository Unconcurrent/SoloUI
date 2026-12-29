using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace SoloDB.Browser;

internal sealed partial class WindowsUpdates(HttpClient client, string directory, Version current) : IDisposable
{
    private const int _maxSize = 256 * 1024 * 1024;
    private readonly string _pending = Path.Combine(directory, "pending.txt");
    private sealed record Release(Version Version, int Size, string Digest);
    private readonly SemaphoreSlim _active = new(1, 1);
    private string Listing(Version version) => Path.Combine(directory, $"{version}.ready.json");
    internal Version Current => current;
    internal Version? Ready { get; private set; }

    private string Setup(Version version) => Path.Combine(directory, $"{version}.setup.exe");

    // A pending version survives a failed setup. The installed version is the evidence of success.
    private Version? PendingVersion() =>
        File.Exists(_pending) && Version.TryParse(File.ReadAllText(_pending), out var version) ? version : null;

    internal string? PreviousAttempt()
    {
        if (PendingVersion() is not { } attempted) return null;
        if (attempted > current) return $"Update to {attempted} did not finish.";
        File.Delete(Listing(attempted));
        File.Delete(Setup(attempted));
        File.Delete(_pending);
        return $"SoloDB Browser updated to {current}.";
    }

    internal async Task CheckAsync(Action<int> progress, CancellationToken token)
    {
        await _active.WaitAsync(token).ConfigureAwait(false);
        try { await Task.Run(() => CheckCoreAsync(progress, token), token).ConfigureAwait(false); }
        finally { _active.Release(); }
    }

    private async Task CheckCoreAsync(Action<int> progress, CancellationToken token)
    {
        Ready = null;
        _deferred = AllUsers ? PendingVersion() : null;
        Ready = FindStaged(token)?.Version;
        using var response = await client.GetAsync("updates/windows-x64.json", token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidDataException("No update feed has been published.");
        response.EnsureSuccessStatusCode();
        var listing = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        var release = Parse(listing);
        var (version, size, expected) = release;
        if (version <= current || version <= Ready) return;

        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.partial");
        try
        {
            await DownloadAsync(version, temporary, size, progress, token).ConfigureAwait(false);
            if (!Matches(temporary, size, expected))
                throw new InvalidDataException("The downloaded installer does not match the release.");
            File.Move(temporary, Setup(version), overwrite: true);
            await File.WriteAllBytesAsync(temporary, listing, token).ConfigureAwait(false);
            File.Move(temporary, Listing(version), overwrite: true);
            Ready = version;
        }
        finally { File.Delete(temporary); }
    }

    private static Release Parse(byte[] listing)
    {
        using var json = JsonDocument.Parse(listing);
        var entry = json.RootElement;
        if (entry.ValueKind != JsonValueKind.Object ||
            !entry.TryGetProperty("version", out var number) || number.ValueKind != JsonValueKind.String ||
            !Version.TryParse(number.GetString(), out var version) || version.Build < 0 || version.Revision >= 0 ||
            version.ToString() != number.GetString() ||
            !entry.TryGetProperty("sizeBytes", out var length) || length.ValueKind != JsonValueKind.Number ||
            !length.TryGetInt32(out var size) || size is <= 0 or > _maxSize ||
            !entry.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
            hash.GetString() is not { Length: 64 } expected)
            throw new InvalidDataException("Invalid SoloDB Browser update listing.");
        return new(version, size, expected);
    }

    private Release? FindStaged(CancellationToken token)
    {
        if (!Directory.Exists(directory)) return null;
        Release? best = null;
        foreach (string file in Directory.EnumerateFiles(directory, "*.ready.json"))
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var entry = Parse(File.ReadAllBytes(file));
                if (entry.Version <= current || entry.Version <= best?.Version || file != Listing(entry.Version)) continue;
                if (Matches(Setup(entry.Version), entry.Size, entry.Digest))
                    best = entry;
            }
            catch (Exception error) when (error is FileNotFoundException or InvalidDataException or JsonException)
            {
                // A damaged or incomplete local release is never a candidate for handoff.
            }
        }
        return best;
    }

    private static bool Matches(string path, int size, string expected)
    {
        using var input = File.OpenRead(path);
        if (input.Length != size) return false;
        var digest = SHA256.HashData(input);
        return string.Equals(Convert.ToHexString(digest), expected, StringComparison.OrdinalIgnoreCase);
    }

    private async Task DownloadAsync(Version version, string temporary, int size, Action<int> progress, CancellationToken token)
    {
        string url = $"releases/windows-x64/{version}/SoloDB-Browser-Setup-x64.exe";
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != size)
            throw new InvalidDataException("Unexpected update size.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        var buffer = new byte[65536];
        int received = 0, percent = -1;
        while (true)
        {
            int count = await input.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > size) throw new InvalidDataException("Update exceeds its advertised size.");
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int value = (int)(100L * received / size);
            if (percent == value) continue;
            percent = value;
            progress(value);
        }
        if (received != size) throw new InvalidDataException("The installer download was interrupted.");
    }

    internal void Finish(Mutex running)
    {
        client.CancelPendingRequests();
        _active.Wait();

        // A peer may have downloaded a newer release even while this window was offline.
        running.Dispose();
        if (HasPeer() || !Directory.Exists(directory)) return;
        var release = FindStaged(CancellationToken.None);
        CleanCache(release?.Version);
        if (release == null) return;
        var version = release.Version;
        if (AllUsers && version == PendingVersion()) return;
        File.WriteAllText(_pending, version.ToString());
        using var setup = Process.Start(SetupStart(Setup(version)));
    }

    // If Windows elevation was declined, keep the verified file but wait for an explicit retry.
    private Version? _deferred;
    internal bool NeedsRetry => Ready != null && _deferred == Ready;

    internal void RequestInstall()
    {
        if (!NeedsRetry) return;
        File.Delete(_pending);
        _deferred = null;
    }

    internal static bool IsUpdateError(Exception error) => error is IOException or UnauthorizedAccessException or
        HttpRequestException or InvalidDataException or JsonException or OperationCanceledException;

    private void CleanCache(Version? keep)
    {
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            string file = Path.GetFileName(path);
            if (file.EndsWith(".partial", StringComparison.Ordinal) && Guid.TryParseExact(file[..^8], "N", out _))
                File.Delete(path);
            else
            {
                string stem = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file));
                if (Version.TryParse(stem, out var version) && version != keep &&
                    (path == Setup(version) || path == Listing(version))) File.Delete(path);
            }
        }
    }

    public void Dispose()
    {
        client.Dispose();
        _active.Dispose();
    }
}
