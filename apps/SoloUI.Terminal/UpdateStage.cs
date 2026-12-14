namespace SoloUI.Terminal;

// Only a verified complete file gets a durable ready record. A process lease keeps its bytes stable.
internal sealed class UpdateStage(IUpdateInstallation installation) : IDisposable
{
    private FileStream? _lease;
    private string? _path;
    internal Version? Version { get; private set; }
    private string ReadyPath => Path.Combine(installation.CacheDirectory, "ready");

    internal FileStream AcquireWriter()
    {
        Directory.CreateDirectory(installation.CacheDirectory);
        return new FileStream(Path.Combine(installation.CacheDirectory, "writer"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    internal async Task RestoreAsync(Version current, CancellationToken token)
    {
        foreach (string directory in Directory.EnumerateDirectories(installation.CacheDirectory))
        {
            string name = Path.GetFileName(directory);
            if (StableReleaseFeed.TryReadVersion(name, out var previous) && previous <= current)
            {
                DeleteStage(Path.Combine(directory, installation.Target.ArtifactName));
            }
            else if (name.StartsWith("incoming-", StringComparison.Ordinal) &&
                Guid.TryParseExact(name.AsSpan("incoming-".Length), "N", out _))
            {
                DeleteStage(Path.Combine(directory, installation.Target.ArtifactName));
            }
        }
        if (!File.Exists(ReadyPath)) { Dispose(); _lease = null; _path = null; Version = null; return; }
        string[] record = await File.ReadAllLinesAsync(ReadyPath, token).ConfigureAwait(false);
        if (record is not [var text] || !StableReleaseFeed.TryReadVersion(text, out var version))
        {
            throw new InvalidDataException("The staged release record is incomplete.");
        }
        string path = ArtifactPath(version);
        if (version == Version && version > current) { return; }
        if (version <= current) { File.Delete(ReadyPath); DeleteStage(path); return; }
        var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { await installation.VerifyAsync(path, version, token).ConfigureAwait(false); }
        catch (Exception failure) when (failure is not OperationCanceledException && ApplicationUpdates.IsFailure(failure))
        {
            lease.Dispose();
            DeleteStage(path);
            throw;
        }
        catch { lease.Dispose(); throw; }
        _lease?.Dispose();
        _lease = lease;
        _path = path;
        Version = version;
    }

    internal async Task DownloadAsync(StableReleaseFeed feed, StableRelease release, CancellationToken token)
    {
        Directory.CreateDirectory(installation.CacheDirectory);
        if (File.Exists(ReadyPath) && StableReleaseFeed.TryReadVersion(
            (await File.ReadAllTextAsync(ReadyPath, token).ConfigureAwait(false)).Trim(), out var staged) && staged > release.Version)
        {
            throw new IOException("A newer SoloTerm release is already staged by another window.");
        }
        string incoming = Path.Combine(installation.CacheDirectory, $"incoming-{Guid.NewGuid():N}");
        Directory.CreateDirectory(incoming);
        string path = Path.Combine(incoming, installation.Target.ArtifactName);
        FileStream? lease = null;
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                32 * 1024, FileOptions.Asynchronous))
            {
                await feed.DownloadAsync(release, file, null, token).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }
            lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            await installation.VerifyAsync(path, release.Version, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lease.Dispose();
            lease = null;
            string final = ArtifactPath(release.Version);
            string directory = Path.GetDirectoryName(final)!;
            if (!Directory.Exists(directory)) { Directory.Move(incoming, directory); }
            else
            {
                // Another normal instance may already have staged these bytes. Verify its file as well.
                try { await installation.VerifyAsync(final, release.Version, token).ConfigureAwait(false); }
                catch (InvalidDataException)
                {
                    DeleteStage(final);
                    Directory.Move(incoming, directory);
                }
            }
            lease = new FileStream(final, FileMode.Open, FileAccess.Read, FileShare.Read);
            string record = Path.Combine(installation.CacheDirectory, $"ready-{Guid.NewGuid():N}");
            try
            {
                await File.WriteAllTextAsync(record, release.Version.ToString(3), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                File.Move(record, ReadyPath, overwrite: true);
            }
            finally { File.Delete(record); }
            string? old = _path;
            _lease?.Dispose();
            _lease = lease;
            lease = null;
            _path = final;
            Version = release.Version;
            if (old is not null && old != final) { DeleteStage(old); }
        }
        finally
        {
            lease?.Dispose();
            if (Directory.Exists(incoming)) { Directory.Delete(incoming, recursive: true); }
        }
    }

    internal async Task HandOffAsync()
    {
        if (_path is not { } path || Version is not { } version || !File.Exists(ReadyPath)) { return; }
        // Another instance can cancel or supersede the common stage while this window is still open.
        string ready = await File.ReadAllTextAsync(ReadyPath).ConfigureAwait(false);
        if (ready.Trim() != version.ToString(3)) { return; }
        await installation.HandOffAsync(path, version).ConfigureAwait(false);
    }

    internal bool Clear(Version? displayed = null)
    {
        if (displayed is not null && (!File.Exists(ReadyPath) ||
            File.ReadAllText(ReadyPath).Trim() != displayed.ToString(3))) { return false; }
        File.Delete(ReadyPath);
        _lease?.Dispose();
        _lease = null;
        if (_path is { } path) { DeleteStage(path); }
        _path = null;
        Version = null;
        return true;
    }

    private string ArtifactPath(Version version) =>
        Path.Combine(installation.CacheDirectory, version.ToString(3), installation.Target.ArtifactName);

    private static void DeleteStage(string path)
    {
        try
        {
            File.Delete(path);
            File.Delete(Path.Combine(Path.GetDirectoryName(path)!, "setup.log"));
            File.Delete(Path.Combine(Path.GetDirectoryName(path)!, "activation.log"));
            foreach (string installer in Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "installer-*.pkg"))
            {
                string name = Path.GetFileNameWithoutExtension(installer);
                if (!Guid.TryParseExact(name.AsSpan("installer-".Length), "N", out _)) { continue; }
                File.Delete(installer);
                File.Delete(installer + ".sig");
            }
            Directory.Delete(Path.GetDirectoryName(path)!);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => _lease?.Dispose();
}
