using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoloUI.Platform;

namespace SoloUI.Terminal.Session;

internal sealed record SavedWindow(Guid Id, SavedTab[] Tabs, Guid SelectedTab, SavedPlacement? Placement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DesktopSessionToken? DesktopSession = null);
internal sealed record SavedTab(Guid Id, string? Title, Guid ActivePane, SavedLayout Layout, bool Hidden = false);
internal sealed record SavedLayout(SavedPane? Pane, SavedLayout? First = null, SavedLayout? Second = null,
    Orientation Orientation = Orientation.Horizontal, float Position = 0, bool Visible = true, SavedDock? Dock = null);
internal sealed record SavedDock(Guid Id, string? Title, Guid ActivePane, bool First);
internal sealed record SavedPane(Guid Id, string? Directory, string? Shell, string? Title, bool Elevated, bool External,
    float Zoom, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? ZoomOffset = null);
internal sealed record SavedPlacement(float Width, float Height, DesktopCoordinates? Coordinates, float X, float Y,
    bool Maximized);

[JsonSourceGenerationOptions(MaxDepth = 40)]
[JsonSerializable(typeof(SavedWindow))]
[JsonSerializable(typeof(FishHistoryLocation))]
internal sealed partial class WorkspaceJson : JsonSerializerContext;

internal sealed class SessionWorkspace(string root)
{
    private const int _maxManifestLength = 1024 * 1024;
    private string Marker => Path.Combine(root, "current");

    internal static SessionWorkspace? FromLaunch(TerminalLaunch? launch)
    {
        if (launch?.UserConfigPath is not { } userConfig || launch.ConfigPath == "NONE") { return null; }
        string scope = "default";
        if (launch.ConfigPath is { } config)
        {
            if (OperatingSystem.IsWindows()) { config = config.ToUpperInvariant(); }
            scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config)));
        }
        return new(Path.Combine(Path.GetDirectoryName(userConfig)!, "sessions", scope));
    }

    internal bool Enabled => Current() is not null;
    internal bool IsCurrent(string generation) => Current() == generation;

    internal List<SessionGroup> Open(bool restore)
    {
        var groups = new List<SessionGroup>();
        try
        {
            if (!Directory.Exists(root)) { return groups; }
            using var startup = OpenLease(Path.Combine(root, "startup.lock"));
            if (startup is null) { return groups; }
            ReapRetired();
            if (Current() is not { } generation) { return groups; }
            string directory = Path.Combine(root, generation);
            Directory.CreateDirectory(directory);
            var groupPaths = Directory.GetDirectories(directory);
            bool cold = restore;
            if (cold)
            {
                foreach (var path in groupPaths)
                {
                    if (!Guid.TryParseExact(Path.GetFileName(path), "N", out _)) { continue; }
                    using var live = OpenLease(Path.Combine(path, "live.lock"));
                    if (live is null) { cold = false; break; }
                }
            }

            if (cold)
            {
                foreach (var path in groupPaths)
                {
                    if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var id)) { continue; }
                    if (ReadWindow(Path.Combine(path, "window.json"), id) is not { } saved) { continue; }
                    if (OpenLease(Path.Combine(path, "live.lock")) is { } lease)
                    {
                        groups.Add(new(this, generation, path, id, lease, saved));
                    }
                }
            }

            if (groups.Count == 0)
            {
                Guid id = Guid.NewGuid();
                string path = Path.Combine(directory, id.ToString("N"));
                Directory.CreateDirectory(path);
                if (OpenLease(Path.Combine(path, "live.lock")) is { } live)
                {
                    groups.Add(new(this, generation, path, id, live, saved: null));
                }
            }
        }
        catch (Exception error) when (IsFileError(error)) { }
        return groups;
    }

    internal void SetEnabled(bool enabled)
    {
        if (enabled == Enabled) { return; }
        Clear(enabled);
    }

    internal void Clear(bool enabled = true)
    {
        Directory.CreateDirectory(root);
        using var startup = OpenLease(Path.Combine(root, "startup.lock"))
            ?? throw new IOException("SoloTerm is opening another window. Try again in a moment.");
        if (enabled) { SetCurrent(); }
        else { File.Delete(Marker); }
        ReapRetired();
    }

    private void SetCurrent()
    {
        var stage = Marker + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(stage, Guid.NewGuid().ToString("N"));
            File.Move(stage, Marker, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    private string? Current()
    {
        try
        {
            using var file = new FileStream(Marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length != 32) { return null; }
            using var reader = new StreamReader(file, Encoding.ASCII);
            string value = reader.ReadToEnd();
            return Guid.TryParseExact(value, "N", out _) ? value : null;
        }
        catch (Exception error) when (IsFileError(error)) { return null; }
    }

    internal void ReapRetired()
    {
        try
        {
            if (!Directory.Exists(root)) { return; }
            string? current = Current();
            foreach (var path in Directory.EnumerateDirectories(root))
            {
                if (Path.GetFileName(path) is not { } generation ||
                    !Guid.TryParseExact(generation, "N", out _)) { continue; }
                bool retired = generation != current;
                if (!retired && OperatingSystem.IsWindows()) { continue; }
                foreach (var group in Directory.EnumerateDirectories(path))
                {
                    if (!Guid.TryParseExact(Path.GetFileName(group), "N", out var groupId)) { continue; }
                    try
                    {
                        using var lease = OpenLease(Path.Combine(group, "live.lock"));
                        if (lease is null) { continue; }
                        if (retired) { PruneDiscarded(group, groupId); }
                        else { RetryFishRetirement(group, groupId); }
                    }
                    catch (Exception error) when (IsFileError(error)) { }
                }
            }
        }
        catch (Exception error) when (IsFileError(error)) { }
    }

    private static void RetryFishRetirement(string group, Guid groupId)
    {
        if (!Directory.EnumerateFiles(group).Any(FishHistory.IsLocationFile)) { return; }
        string manifest = Path.Combine(group, "window.json");
        if (ReadWindow(manifest, groupId) is not { } saved)
        {
            // An unreadable layout cannot establish which panes have retired.
            try { _ = File.GetAttributes(manifest); }
            catch (FileNotFoundException) { FishHistory.Prune(group, groupId); }
            return;
        }
        HashSet<Guid> retained = [];
        foreach (var tab in saved.Tabs)
        {
            if (!CollectPanes(tab?.Layout, retained)) { return; }
        }
        FishHistory.Prune(group, groupId, retained);

        static bool CollectPanes(SavedLayout? layout, HashSet<Guid> retained)
        {
            if (layout is null) { return false; }
            return layout.Pane is { } pane ? pane.Id != Guid.Empty && retained.Add(pane.Id) :
                CollectPanes(layout.First, retained) && CollectPanes(layout.Second, retained);
        }
    }

    internal static void PruneDiscarded(string group, Guid groupId)
    {
        FishHistory.Prune(group, groupId);
        foreach (var file in Directory.EnumerateFiles(group))
        {
            if (Path.GetFileName(file) != "live.lock" && !FishHistory.IsLocationFile(file))
            {
                try { File.Delete(file); }
                catch (Exception error) when (IsFileError(error)) { }
            }
        }
    }

    private static SavedWindow? ReadWindow(string file, Guid id)
    {
        try
        {
            using var input = File.OpenRead(file);
            if (input.Length > _maxManifestLength) { return null; }
            var saved = JsonSerializer.Deserialize(input, WorkspaceJson.Default.SavedWindow);
            return saved is { Tabs.Length: > 0 and <= 256 } && saved.Id == id ? saved : null;
        }
        catch (Exception error) when (IsFileError(error) || error is JsonException) { return null; }
    }

    private static FileStream? OpenLease(string path)
    {
        try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (Exception error) when (IsFileError(error)) { return null; }
    }

    internal static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException;
}

internal sealed class SessionGroup(SessionWorkspace owner, string generation, string directory, Guid id, FileStream lease,
    SavedWindow? saved) : IDisposable
{
    internal const string BashHistoryExtension = ".bash-history";
    internal const string ZshHistoryExtension = ".zsh-history";

    private bool _discarded;
    private readonly HashSet<Guid> _stoppingPanes = [];
    private IReadOnlySet<Guid>? _savedPanes;
    internal Guid Id => id;
    internal SavedWindow? Saved => saved;
    internal bool Current => !_discarded && owner.IsCurrent(generation);
    internal string HistoryPath(Guid pane) => Path.Combine(directory, pane.ToString("N") + ".history");
    internal string TranscriptPath(Guid pane) => Path.Combine(directory, pane.ToString("N") + ".rows");

    internal async ValueTask WriteAsync(string file, ReadOnlyMemory<byte> data)
    {
        if (!Current) { return; }
        var stage = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var writer = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
            {
                await writer.WriteAsync(data);
            }
            if (Current) { File.Move(stage, file, overwrite: true); }
        }
        finally { File.Delete(stage); }
    }

    internal async ValueTask CommitAsync(SavedWindow state, IReadOnlySet<Guid> retained)
    {
        if (!Current) { return; }
        var path = Path.Combine(directory, "window.json");
        if (state.Tabs.Length == 0) { File.Delete(path); }
        else { await WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(state, WorkspaceJson.Default.SavedWindow)); }
        if (!Current) { return; }
        _savedPanes = retained;
        PruneUnretained(retained);
    }

    // A committed layout can omit a still-stopping pane. Its files stay eligible for the native
    // writer until Stop completes, even when the window has no more checkpoints scheduled.
    internal async Task PruneAfterStopAsync(Guid pane, Task stopped)
    {
        if (stopped.IsCompletedSuccessfully) { return; }
        _stoppingPanes.Add(pane);
        await stopped.WaitAsync(CancellationToken.None);
        _stoppingPanes.Remove(pane);
        if (_savedPanes is not { } retained || retained.Contains(pane) || !Current) { return; }
        try { PruneUnretained(retained); }
        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { } // The next checkpoint retries failed cleanup.
    }

    private void PruneUnretained(IReadOnlySet<Guid> retained)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (Path.GetExtension(file) is ".rows" or ".history" or BashHistoryExtension or ZshHistoryExtension &&
                Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var pane) &&
                !retained.Contains(pane) && !_stoppingPanes.Contains(pane))
            {
                File.Delete(file);
            }
        }
        FishHistory.Prune(directory, id, retained, _stoppingPanes);
    }

    internal ValueTask DiscardAsync()
    {
        _discarded = true;
        File.Delete(Path.Combine(directory, "window.json"));
        return default;
    }

    public void Dispose()
    {
        try
        {
            if (_discarded) { SessionWorkspace.PruneDiscarded(directory, id); }
        }
        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { }
        finally { lease.Dispose(); }
        if (!Current) { owner.ReapRetired(); }
    }
}

