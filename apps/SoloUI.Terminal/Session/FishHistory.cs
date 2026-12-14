using System.Text.Json;

namespace SoloUI.Terminal.Session;

internal sealed record FishHistoryLocation(string Directory, string? PendingDirectory = null, bool Publishing = false,
    Guid? HomeId = null, Guid? PendingHomeId = null, bool LegacyMove = false, bool LegacyCopyPublished = false,
    string? ProvisionalDirectory = null, Guid? ProvisionalHomeId = null, bool ProvisionalTransferred = false,
    FishHistoryRetirement Retired = FishHistoryRetirement.None);

[Flags]
internal enum FishHistoryRetirement { None = 0, Source = 1, Destination = 2 }

internal static partial class FishHistory
{
    private const string _locationExtension = ".fish-location";
    private const string _suffix = "_history";
    private const string _legacyStageSuffix = ".soloterm-copy";
    private const string _mergeStageSuffix = ".soloterm-merge";
    private const string _homeMarker = ".soloterm-history-home";
    private const string _provisional = "_provisional";

    internal static string Prepare(string panePath, out bool waitingForSource)
    {
        string directory = DataDirectory() ?? throw new IOException("Fish's data directory is unavailable.");
        return Prepare(panePath, directory, DefaultDataDirectory(), out waitingForSource);
    }

    internal static string Prepare(string panePath, string directory, string? legacyDirectory,
        out bool waitingForSource)
    {
        string group = Path.GetFileName(Path.GetDirectoryName(panePath)) ?? throw new IOException("The pane has no saved group.");
        string session = Prefix(group) + Path.GetFileNameWithoutExtension(panePath);
        string locationPath = Path.ChangeExtension(panePath, _locationExtension);
        waitingForSource = false;
        var location = Read(locationPath);
        if (location is { Retired: not FishHistoryRetirement.None })
        {
            throw new IOException("This pane's saved Fish history has been retired.");
        }
        if (location is null)
        {
            string existing = legacyDirectory is not null && legacyDirectory != directory &&
                File.Exists(FileName(legacyDirectory, session)) ? legacyDirectory : directory;
            Directory.CreateDirectory(existing);
            location = new(existing, HomeId: IdentifyHome(existing));
            if (existing != directory)
            {
                Directory.CreateDirectory(directory);
                location = location with { PendingDirectory = directory, PendingHomeId = IdentifyHome(directory), LegacyMove = true };
            }
            Save(locationPath, location);
        }
        if (location.PendingDirectory is not null)
        {
            location = CompleteMove(locationPath, session, location);
            if (location.PendingDirectory is { } pending)
            {
                if (pending != directory)
                    throw new IOException("Fish has an unfinished history move to another data directory.");
                waitingForSource = true;
                return location.PendingHomeId is not null ? session :
                    PrepareProvisional(locationPath, directory, session, location);
            }
        }
        if (location.Directory == directory)
        {
            if ((location.HomeId is null && !UnconfirmedEntryExists(FileName(directory, session))) ||
                (location.ProvisionalDirectory == directory && !IsRecordedDirectoryAvailable(directory, location.HomeId)))
            {
                return PrepareProvisional(locationPath, directory, session, location);
            }
            ConfirmRecordedHome(locationPath, directory, session, ref location);
            _ = TransferProvisional(locationPath, location, directory, session, prepend: false);
        }
        else
        {
            Directory.CreateDirectory(directory);
            location = location with { PendingDirectory = directory, PendingHomeId = IdentifyHome(directory) };
            Save(locationPath, location);
            waitingForSource = CompleteMove(locationPath, session, location).PendingDirectory is not null;
        }
        return session;
    }

    private static string PrepareProvisional(string locationPath, string directory, string session, FishHistoryLocation location)
    {
        if (location.ProvisionalDirectory is { } previous)
        {
            if (previous != directory) { throw new IOException("Another Fish history home is still unresolved."); }
            RequireDirectory(previous, location.ProvisionalHomeId);
        }
        else
        {
            Directory.CreateDirectory(directory);
            location = location with { ProvisionalDirectory = directory, ProvisionalHomeId = IdentifyHome(directory) };
            Save(locationPath, location);
        }
        return session + _provisional;
    }

    private static bool TryInspectSource(string locationPath, string session, string history, ref FishHistoryLocation location,
        out bool exists)
    {
        try
        {
            ConfirmRecordedHome(locationPath, location.Directory, session, ref location);
            exists = EntryExists(history);
            return true;
        }
        catch (Exception error) when (SessionWorkspace.IsFileError(error))
        {
            exists = false;
            return false;
        }
    }

    private static void RequireDirectory(string directory, Guid? homeId)
    {
        if ((File.GetAttributes(directory) & FileAttributes.Directory) == 0 ||
            (homeId is { } expected && ReadHomeId(directory) != expected))
            throw new IOException("The saved Fish data path is unavailable.");
    }

    private static void ConfirmRecordedHome(string locationPath, string directory, string session, ref FishHistoryLocation location,
        bool pending = false)
    {
        Guid? homeId = pending ? location.PendingHomeId : location.HomeId;
        RequireDirectory(directory, homeId);
        if (homeId is not null) { return; }

        // For a legacy record only the pane's own history can distinguish the old home from an empty mount point.
        string history = FileName(directory, session);
        if (pending && !EntryExists(history))
        {
            history += location.Publishing ? _mergeStageSuffix : _legacyStageSuffix;
        }
        RejectHistoryLink(history);
        if (!EntryExists(history)) { throw new IOException("The earlier Fish history file is unavailable."); }
        Guid id = IdentifyHome(directory);
        if (!EntryExists(history)) { throw new IOException("The earlier Fish history file is unavailable."); }
        var confirmed = pending ? location with { PendingHomeId = id } : location with { HomeId = id };
        Save(locationPath, confirmed);
        location = confirmed;
    }

    // A mount point can remain accessible when its original data disappears.
    private static Guid IdentifyHome(string directory)
    {
        if (ReadHomeId(directory) is { } current) { return current; }
        Guid id = Guid.NewGuid();
        string marker = Path.Combine(directory, _homeMarker);
        string stage = marker + "." + id.ToString("N");
        try
        {
            using (var file = new FileStream(stage, FileMode.CreateNew))
            {
                file.Write(id.ToByteArray());
                file.Flush(flushToDisk: true);
            }
            try { File.Move(stage, marker); }
            catch (IOException) when (EntryExists(marker)) { }
            return ReadHomeId(directory) ?? throw new IOException("The Fish data home changed while it was being opened.");
        }
        finally { File.Delete(stage); }
    }

    private static Guid? ReadHomeId(string directory)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(directory, _homeMarker));
            Span<byte> bytes = stackalloc byte[16];
            if (file.Length != bytes.Length) { throw new IOException("The Fish data home marker is invalid."); }
            file.ReadExactly(bytes);
            return new Guid(bytes);
        }
        catch (FileNotFoundException) { return null; }
    }

    private static bool EntryExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private static bool UnconfirmedEntryExists(string path)
    {
        try { return EntryExists(path); }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void RejectHistoryLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null) { throw new IOException("A Fish history file is a symbolic link."); }
    }

    internal static bool IsLocationFile(string path) => Path.GetExtension(path) == _locationExtension;

    internal static void Prune(string workspaceGroup, Guid group, IReadOnlySet<Guid>? retained = null,
        IReadOnlySet<Guid>? stopping = null)
    {
        if (OperatingSystem.IsWindows()) { return; }
        string prefix = Prefix(group.ToString("N"));
        HashSet<Guid>? unresolved = null;
        foreach (var path in Directory.EnumerateFiles(workspaceGroup, "*" + _locationExtension))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var pane) || Keep(pane)) { continue; }
            try
            {
                if (TryRetireRecord(path, prefix + pane.ToString("N"))) { File.Delete(path); }
                else { (unresolved ??= []).Add(pane); }
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error)) { (unresolved ??= []).Add(pane); }
        }
        var current = DataDirectory();
        var legacy = DefaultDataDirectory();
        PruneLegacy(current);
        if (legacy != current) { PruneLegacy(legacy); }
        return;

        bool Keep(Guid pane) => retained?.Contains(pane) == true || stopping?.Contains(pane) == true;

        void PruneLegacy(string? root)
        {
            if (root is null) { return; }
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, prefix + "*" + _suffix))
                {
                    var name = Path.GetFileName(file.AsSpan());
                    if (name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(_suffix, StringComparison.Ordinal) &&
                        Guid.TryParseExact(name[prefix.Length..^_suffix.Length], "N", out var pane) &&
                        !Keep(pane) && unresolved?.Contains(pane) != true)
                    {
                        try { File.Delete(file); }
                        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { }
                    }
                }
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error)) { }
        }
    }

    private static bool TryRetireRecord(string path, string session)
    {
        if (Read(path) is not { } location) { return true; }
        location = RetireProvisional(path, location, session);
        if (location.HomeId is null && location.PendingHomeId is null && location.PendingDirectory is { } unmarkedTarget)
        {
            // A legacy source and target can alias. Observe both names before unlinking either.
            TryConfirmHome(path, location.Directory, session, ref location);
            TryConfirmHome(path, unmarkedTarget, session, ref location, pending: true);
        }
        var retired = location.Retired;
        if (!retired.HasFlag(FishHistoryRetirement.Source) && TryRetireHome(path, location.Directory, session, ref location))
        {
            retired |= FishHistoryRetirement.Source;
        }
        var required = FishHistoryRetirement.Source;
        if (location.PendingDirectory is { } pending)
        {
            required |= FishHistoryRetirement.Destination;
            if (!retired.HasFlag(FishHistoryRetirement.Destination) &&
                TryRetireHome(path, pending, session, ref location, pending: true))
            {
                retired |= FishHistoryRetirement.Destination;
            }
        }
        if (retired == required && location.ProvisionalDirectory is null) { return true; }
        if (retired != location.Retired) { Save(path, location with { Retired = retired }); }
        return false;
    }

    private static bool TryRetireHome(string locationPath, string directory, string session, ref FishHistoryLocation location,
        bool pending = false)
    {
        return TryConfirmHome(locationPath, directory, session, ref location, pending) &&
            TryDeleteHistory(directory, pending ? location.PendingHomeId : location.HomeId, session);
    }

    private static bool TryConfirmHome(string locationPath, string directory, string session, ref FishHistoryLocation location,
        bool pending = false)
    {
        try
        {
            ConfirmRecordedHome(locationPath, directory, session, ref location, pending);
            return true;
        }
        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { return false; }
    }

    private static bool TryDeleteHistory(string directory, Guid? homeId, string session)
    {
        try
        {
            RequireDirectory(directory, homeId);
            string file = FileName(directory, session);
            File.Delete(file);
            File.Delete(file + _legacyStageSuffix);
            File.Delete(file + _legacyExposureSuffix);
            File.Delete(file + _mergeStageSuffix);
            File.Delete(file + _provisionalStageSuffix);
            RequireDirectory(directory, homeId);
            return true;
        }
        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { return false; }
    }

    private static FishHistoryLocation RetireProvisional(string locationPath, FishHistoryLocation location, string session)
    {
        if (location.ProvisionalDirectory is not { } provisional ||
            !TryDeleteHistory(provisional, location.ProvisionalHomeId, session + _provisional)) { return location; }
        location = location with { ProvisionalDirectory = null, ProvisionalHomeId = null, ProvisionalTransferred = false };
        Save(locationPath, location);
        return location;
    }

    private static FishHistoryLocation? Read(string path)
    {
        RejectHistoryLink(path);
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length <= 32 * 1024 &&
                JsonSerializer.Deserialize(file, WorkspaceJson.Default.FishHistoryLocation) is { } location &&
                IsDataDirectory(location.Directory) &&
                (location.Retired & ~(FishHistoryRetirement.Source | FishHistoryRetirement.Destination)) == 0 &&
                (!location.LegacyCopyPublished || location.LegacyMove) &&
                (location.PendingDirectory is null ? !location.Publishing && location.PendingHomeId is null && !location.LegacyMove &&
                    !location.Retired.HasFlag(FishHistoryRetirement.Destination) :
                    IsDataDirectory(location.PendingDirectory) && location.PendingDirectory != location.Directory) &&
                (location.ProvisionalDirectory is null ? location.ProvisionalHomeId is null && !location.ProvisionalTransferred :
                    IsDataDirectory(location.ProvisionalDirectory) && location.ProvisionalHomeId is not null))
            {
                return location;
            }
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException error) { throw new IOException("The saved Fish history location is invalid.", error); }
        throw new IOException("The saved Fish history location is invalid.");
    }

    private static void Save(string path, FishHistoryLocation location)
    {
        string stage = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(stage, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(file, location, WorkspaceJson.Default.FishHistoryLocation);
                file.Flush(flushToDisk: true);
            }
            File.Move(stage, path, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    private static bool IsDataDirectory(string? directory) =>
        directory is not null && !directory.Contains('\0', StringComparison.Ordinal) &&
        Path.IsPathFullyQualified(directory) && Path.GetFileName(directory) == "fish";

    private static string Prefix(string group) => "soloterm_" + group + "_";
    private static string FileName(string directory, string session) => Path.Combine(directory, session + _suffix);

    private static string? DataDirectory()
    {
        string? data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return string.IsNullOrEmpty(data) ? DefaultDataDirectory() : FishDirectory(data);
    }

    private static string? DefaultDataDirectory()
    {
        string home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.IsPathFullyQualified(home) ? FishDirectory(Path.Combine(home, ".local", "share")) : null;
    }

    private static string? FishDirectory(string root) =>
        Path.IsPathFullyQualified(root) ? Path.Combine(Path.GetFullPath(root), "fish") : null;
}
