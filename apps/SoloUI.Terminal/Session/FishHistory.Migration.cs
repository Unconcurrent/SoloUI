using System.Text;

namespace SoloUI.Terminal.Session;

internal static partial class FishHistory
{
    private const string _provisionalStageSuffix = ".soloterm-provisional-copy";
    private const string _legacyExposureSuffix = ".soloterm-exposed";

    private static FishHistoryLocation CompleteMove(string locationPath, string session, FishHistoryLocation location)
    {
        string destination = location.PendingDirectory ?? throw new InvalidOperationException("No Fish history move is pending.");
        string from = FileName(location.Directory, session);
        string to = FileName(destination, session);
        string stage = to + _mergeStageSuffix;
        string legacyStage = to + _legacyStageSuffix;
        bool sourceAvailable = false, fromExists = false;
        if (!location.Publishing)
        {
            sourceAvailable = TryInspectSource(locationPath, session, from, ref location, out fromExists);
        }
        if (location.PendingHomeId is null)
        {
            if (sourceAvailable) { Directory.CreateDirectory(destination); }
            else if (!UnconfirmedEntryExists(to) && !UnconfirmedEntryExists(legacyStage) && !UnconfirmedEntryExists(stage))
            {
                return location;
            }
            RequireDirectory(destination, null);
            location = location with { PendingHomeId = IdentifyHome(destination), LegacyMove = !location.Publishing };
            Save(locationPath, location);
        }
        RequireDirectory(destination, location.PendingHomeId);
        RejectHistoryLink(to);
        RejectHistoryLink(stage);
        RejectHistoryLink(legacyStage);
        RejectHistoryLink(to + _legacyExposureSuffix);
        if (!location.Publishing)
        {
            if (!sourceAvailable)
            {
                return PreparePendingDestination(locationPath, location, destination, session);
            }
            location = TransferProvisional(locationPath, location, destination, session, prepend: true);
            RejectHistoryLink(from);
            if (fromExists)
            {
                // Paths with different spellings may still name the same native Fish directory.
                string oldStage = from + _mergeStageSuffix;
                File.Delete(oldStage);
                File.Delete(stage);
                bool sameDirectory;
                using (var output = OpenStage(stage))
                {
                    sameDirectory = EntryExists(oldStage);
                    if (!sameDirectory)
                    {
                        CopyHistory(from, to, output, location.LegacyMove, legacyStage, location.LegacyCopyPublished);
                        output.Flush(flushToDisk: true);
                    }
                }
                if (sameDirectory) { File.Delete(stage); }
                else
                {
                    location = location with { Publishing = true };
                    Save(locationPath, location);
                }
            }
            else if (!location.LegacyCopyPublished && EntryExists(legacyStage) && !EntryExists(to))
            {
                File.Move(legacyStage, to);
            }
        }
        if (location.Publishing)
        {
            // Moving the stage consumes it. A retry after publication must leave Fish's newer writes
            // alone and finish retiring the same source without incorporating it again.
            if (EntryExists(stage)) { File.Move(stage, to, overwrite: true); }
            location = TransferProvisional(locationPath, location, destination, session, prepend: true);
            if (!TryRetireHome(locationPath, location.Directory, session, ref location)) { return location; }
        }
        File.Delete(to + _legacyStageSuffix);
        File.Delete(to + _legacyExposureSuffix);
        var moved = new FishHistoryLocation(destination, HomeId: location.PendingHomeId,
            ProvisionalDirectory: location.ProvisionalDirectory, ProvisionalHomeId: location.ProvisionalHomeId,
            ProvisionalTransferred: location.ProvisionalTransferred);
        Save(locationPath, moved);
        return moved;
    }

    private static FishHistoryLocation PreparePendingDestination(string locationPath, FishHistoryLocation location, string directory,
        string session)
    {
        string target = FileName(directory, session);
        string stage = target + _mergeStageSuffix;
        string legacyCopy = target + _legacyStageSuffix;
        if (location.LegacyMove && !location.LegacyCopyPublished && EntryExists(legacyCopy))
        {
            using (var output = OpenStage(stage))
            {
                CopyHistory(legacyCopy, target, output, reconcile: true);
                output.Flush(flushToDisk: true);
            }
            File.Move(stage, target, overwrite: true);
        }
        bool prepend = !location.LegacyMove || !EntryExists(target);
        location = TransferProvisional(locationPath, location, directory, session, prepend);
        if (!location.LegacyMove || !EntryExists(target)) { return location; }

        RememberLegacyExposure(target, stage, legacyCopy, location.LegacyCopyPublished);
        if (location.LegacyCopyPublished) { return location; }
        location = location with { LegacyCopyPublished = true };
        Save(locationPath, location);
        return location;
    }

    private static void RememberLegacyExposure(string target, string stage, string legacyCopy, bool alreadyExposed)
    {
        string exposure = target + _legacyExposureSuffix;
        string? earlier = null;
        if (EntryExists(exposure))
        {
            using var seen = File.OpenRead(exposure);
            using var current = File.OpenRead(target);
            if (StartsWith(seen, current)) { return; }
            earlier = exposure;
        }
        else if (alreadyExposed && EntryExists(legacyCopy))
        {
            earlier = legacyCopy;
        }
        // Snapshot the final target before Fish can edit it. Keep the legacy stage for partial-record repair.
        using (var output = OpenStage(stage))
        {
            if (earlier is not null) { CopyHistory(earlier, target, output, reconcile: true); }
            else
            {
                using var current = File.OpenRead(target);
                current.CopyTo(output);
            }
            output.Flush(flushToDisk: true);
        }
        File.Move(stage, exposure, overwrite: true);
    }

    private static FishHistoryLocation TransferProvisional(string locationPath, FishHistoryLocation location, string directory,
        string session, bool prepend)
    {
        if (location.ProvisionalDirectory is not { } provisional) { return location; }
        if (location.ProvisionalTransferred) { return RetireProvisional(locationPath, location, session); }

        string from = FileName(provisional, session + _provisional);
        if (!IsRecordedDirectoryAvailable(provisional, location.ProvisionalHomeId)) { return location; }
        RejectHistoryLink(from);
        if (EntryExists(from))
        {
            string to = FileName(directory, session);
            string stage = to + _provisionalStageSuffix;
            RejectHistoryLink(to);
            RejectHistoryLink(stage);
            using (var output = OpenStage(stage))
            {
                if (prepend || !EntryExists(to)) { CopyHistory(from, to, output, reconcile: true); }
                else { CopyHistory(to, from, output, reconcile: true, matchSuffix: true); }
                output.Flush(flushToDisk: true);
            }
            File.Move(stage, to, overwrite: true);
            location = location with { ProvisionalTransferred = true };
            Save(locationPath, location);
        }
        return RetireProvisional(locationPath, location, session);
    }

    private static bool IsRecordedDirectoryAvailable(string path, Guid? homeId)
    {
        try { RequireDirectory(path, homeId); return true; }
        catch (Exception error) when (SessionWorkspace.IsFileError(error)) { return false; }
    }

    private static FileStream OpenStage(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) { options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; }
        return new FileStream(path, options);
    }

    private static void CopyHistory(string source, string destination, Stream output, bool reconcile, string? olderStage = null,
        bool legacyCopyPublished = false, bool matchSuffix = false)
    {
        using var earlier = File.OpenRead(source);
        using var recent = EntryExists(destination) ? File.OpenRead(destination) : null;
        using var copied = reconcile && olderStage is not null && EntryExists(olderStage) ? File.OpenRead(olderStage) : null;
        string exposurePath = destination + _legacyExposureSuffix;
        using var captured = legacyCopyPublished && EntryExists(exposurePath) ? File.OpenRead(exposurePath) : null;
        if (legacyCopyPublished && (captured ?? copied) is { } exposed &&
            TryCopyAfterExposure(earlier, recent, exposed, copied, output)) { return; }
        earlier.Position = 0;
        if (recent is null) { earlier.CopyTo(output); return; }

        long recentStart = 0;
        if (reconcile)
        {
            if (StartsWith(recent, earlier)) { recent.Position = 0; recent.CopyTo(output); return; }
            if (Matches(earlier, recent, matchSuffix)) { earlier.Position = 0; earlier.CopyTo(output); return; }
            if (copied is not null && StartsWith(earlier, copied) && StartsWith(recent, copied))
            {
                recentStart = copied.Length;
            }
            if (HasNativeRecordAt(earlier, 0) && HasNativeRecordAt(recent, recentStart))
            {
                CopyDistinctRecords(earlier, recent, output);
                return;
            }
        }
        earlier.Position = 0;
        earlier.CopyTo(output);
        if (earlier.Length != 0)
        {
            earlier.Position = earlier.Length - 1;
            if (earlier.ReadByte() != '\n') { output.WriteByte((byte)'\n'); }
        }
        recent.Position = recentStart;
        recent.CopyTo(output);
    }

    private const string _commandHeader = "- cmd: ";

    private static bool TryCopyAfterExposure(Stream earlier, Stream? recent, Stream exposed, Stream? copied, Stream output)
    {
        if (StartsWith(exposed, earlier))
        {
            recent?.CopyTo(output);
            return true;
        }
        if (!HasNativeRecordAt(earlier, 0) || !HasNativeRecordAt(exposed, 0) ||
            (recent is { Length: > 0 } && !HasNativeRecordAt(recent, 0))) { return false; }

        // Repair a truncated record only while the target still contains all the exposed bytes.
        if (recent is not null && copied is not null && copied.Length < earlier.Length &&
            !HasNativeRecordAt(earlier, copied.Length) && StartsWith(earlier, copied) &&
            StartsWith(recent, copied) && StartsWith(recent, exposed)) { return false; }

        earlier.Position = exposed.Position = 0;
        if (recent is not null) { recent.Position = 0; }
        CopyDistinctRecords(earlier, recent, output, exposed);
        return true;
    }

    private static bool HasNativeRecordAt(Stream file, long offset)
    {
        file.Position = offset;
        Span<byte> bytes = stackalloc byte[_commandHeader.Length];
        bool header = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) == bytes.Length &&
            bytes.SequenceEqual("- cmd: "u8);
        file.Position = offset;
        return header;
    }

    private static void CopyDistinctRecords(Stream earlier, Stream? recent, Stream output, Stream? exposed = null)
    {
        // Latin-1 maps bytes one to one. Compare complete native records without re-encoding command text.
        using var writer = new StreamWriter(output, Encoding.Latin1, bufferSize: 4096, leaveOpen: true);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<string> records = ReadRecords(earlier);
        if (exposed is not null)
        {
            var previouslyShown = ReadRecords(exposed).ToHashSet(StringComparer.Ordinal);
            records = records.Where(record => !previouslyShown.Contains(record));
        }
        if (recent is not null) { records = records.Concat(ReadRecords(recent)); }
        bool needsNewline = false;
        foreach (string record in records)
        {
            if (!seen.Add(record)) { continue; }
            if (needsNewline) { writer.Write('\n'); }
            writer.Write(record);
            needsNewline = record[^1] != '\n';
        }
    }

    private static IEnumerable<string> ReadRecords(Stream file)
    {
        using var reader = new StreamReader(file, Encoding.Latin1, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var record = new StringBuilder();
        int lineStart = 0;
        for (int value; (value = reader.Read()) != -1;)
        {
            record.Append((char)value);
            if (value != '\n') { continue; }
            if (lineStart != 0 && StartsRecord(record, lineStart))
            {
                yield return record.ToString(0, lineStart);
                record.Remove(0, lineStart);
            }
            lineStart = record.Length;
        }
        if (record.Length != 0) { yield return record.ToString(); }
    }

    private static bool StartsRecord(StringBuilder text, int offset)
    {
        if (text.Length - offset < _commandHeader.Length) { return false; }
        for (int i = 0; i < _commandHeader.Length; i++)
        {
            if (text[offset + i] != _commandHeader[i]) { return false; }
        }
        return true;
    }

    private static bool StartsWith(Stream file, Stream prefix) => Matches(file, prefix, suffix: false);

    private static bool Matches(Stream file, Stream sample, bool suffix)
    {
        if (file.Length < sample.Length) { return false; }
        file.Position = suffix ? file.Length - sample.Length : 0;
        sample.Position = 0;
        Span<byte> expected = stackalloc byte[4096], actual = stackalloc byte[4096];
        for (int count; (count = sample.Read(expected)) != 0;)
        {
            file.ReadExactly(actual[..count]);
            if (!expected[..count].SequenceEqual(actual[..count])) { return false; }
        }
        return true;
    }
}
