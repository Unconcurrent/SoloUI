using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoloUI;

internal interface IPersonalizedControl
{
    string? PersonalizationKey { get; }
    bool PersistPersonalization { get; }
    bool PersonalizationReady => true;
    void RestorePersonalization(PersonalizationValue value);
}

internal sealed record PersonalizationValue(string Kind, float? Splitter = null,
    string[]? Schema = null, Dictionary<string, float>? Widths = null);

internal sealed record PersonalizationDocument(int Version, Dictionary<string, Dictionary<string, PersonalizationValue>> Windows);

[JsonSerializable(typeof(PersonalizationDocument))]
internal sealed partial class PersonalizationJson : JsonSerializerContext;

internal sealed class PersonalizationStore
{
    private const int _version = 1;
    private const int _maximumBytes = 4 * 1024 * 1024;
    private readonly string? _path;
    private readonly Stream? _stream;
    private readonly Dictionary<string, WeakReference<Window>> _owners = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<Window, WindowState> _windows = new();
    private Dictionary<string, Dictionary<string, PersonalizationValue>> _values = new(StringComparer.Ordinal);

    internal PersonalizationStore(string path) => _path = Path.GetFullPath(path);
    internal PersonalizationStore(Stream stream) => _stream = stream;

    internal Exception? Load()
    {
        try
        {
            if (_stream is { } stream)
            {
                if (!stream.CanSeek || !stream.CanRead || !stream.CanWrite)
                {
                    return new NotSupportedException("Personalization storage requires a seekable, readable and writable stream.");
                }
                Read(stream);
            }
            else if (_path is { } path) { LoadFile(path); }
            return null;
        }
        catch (Exception error) when (IsStorageError(error) || error is JsonException)
        {
            return new IOException("Could not read application personalization.", error);
        }
    }

    private void LoadFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Read(stream);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private void Read(Stream stream)
    {
        if (stream.Length == 0) { return; }
        if (stream.Length > _maximumBytes) { throw new IOException("Personalization exceeds the supported size."); }
        long original = stream.Position;
        try
        {
            stream.Position = 0;
            var saved = JsonSerializer.Deserialize(stream, PersonalizationJson.Default.PersonalizationDocument);
            if (saved is { Version: _version, Windows: { } windows }) { _values = windows; }
        }
        finally { stream.Position = original; }
    }

    internal void Admit(Window[] pending, List<WindowHost> shown)
    {
        foreach (var group in pending.Where(window => !_windows.TryGetValue(window, out _))
            .GroupBy(window => window.PersonalizationKey ?? string.Empty, StringComparer.Ordinal))
        {
            string scope = group.Key;
            bool hasOwner = _owners.TryGetValue(scope, out var entry) && entry.TryGetTarget(out var owner) &&
                owner.Host is { IsRetiring: false };
            bool admitted = !hasOwner && shown.Count(host => !host.IsRetiring && host.Window?.PersonalizationKey == scope) == 1;
            foreach (var window in group)
            {
                _windows.Add(window, new(scope, admitted));
                if (admitted) { _owners[scope] = new(window); }
            }
        }
    }

    internal void Restore(Window window)
    {
        if (!TryOwn(window, out var state)) { return; }
        var participants = new Dictionary<string, List<IPersonalizedControl>>(StringComparer.Ordinal);
        FindParticipants(window, participants);
        var stored = _values.GetValueOrDefault(state.Scope);
        foreach (var (key, controls) in participants)
        {
            if (state.Controls.ContainsKey(key)) { continue; }
            IPersonalizedControl? control = controls.Count == 1 ? controls[0] : null;
            if (control is { PersonalizationReady: false }) { continue; }
            state.Controls[key] = control is null ? null : new(control);
            if (control is not null && stored?.GetValueOrDefault(key) is { } saved) { control.RestorePersonalization(saved); }
        }
    }

    private static void FindParticipants(Control node, Dictionary<string, List<IPersonalizedControl>> participants)
    {
        if (node is IPersonalizedControl { PersistPersonalization: true, PersonalizationKey: { Length: > 0 } key } participant)
        {
            if (!participants.TryGetValue(key, out var controls)) { participants[key] = controls = []; }
            controls.Add(participant);
        }
        foreach (var child in node.Children) { FindParticipants(child, participants); }
    }

    private bool TryOwn(Window window, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out WindowState? state) =>
        _windows.TryGetValue(window, out state) && state.Admitted &&
        _owners.TryGetValue(state.Scope, out var active) && active.TryGetTarget(out var shown) && shown == window;

    internal Exception? Commit(Control control, Func<PersonalizationValue?, PersonalizationValue?> change)
    {
        if (control.Window is not { } window ||
            control is not IPersonalizedControl { PersistPersonalization: true, PersonalizationKey: { Length: > 0 } key } participant ||
            !TryOwn(window, out var state) ||
            !state.Controls.TryGetValue(key, out var entry) || entry is null ||
            !entry.TryGetTarget(out var admitted) || !ReferenceEquals(participant, admitted)) { return null; }

        if (!_values.TryGetValue(state.Scope, out var stored) || stored is null)
        {
            _values[state.Scope] = stored = new(StringComparer.Ordinal);
        }
        stored.TryGetValue(key, out var previous);
        if (change(previous) is not { } value) { return null; }
        stored[key] = value;
        try
        {
            Write(JsonSerializer.SerializeToUtf8Bytes(new PersonalizationDocument(_version, _values),
                PersonalizationJson.Default.PersonalizationDocument));
            return null;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            if (previous is null) { stored.Remove(key); }
            else { stored[key] = previous; }
            return new IOException("Could not save application personalization.", error);
        }
    }

    private void Write(byte[] bytes)
    {
        if (bytes.Length > _maximumBytes) { throw new IOException("Personalization exceeds the supported size."); }
        if (_stream is { } stream)
        {
            stream.Position = 0;
            stream.Write(bytes);
            stream.SetLength(bytes.Length);
            stream.Flush();
        }
        else if (_path is { } path) { WriteFile(path, bytes); }
    }

    private static void WriteFile(string path, byte[] bytes)
    {
        string folder = Path.GetDirectoryName(path) ?? throw new IOException("Personalization must name a file.");
        Directory.CreateDirectory(folder);
        string staged = Path.Combine(folder, Path.GetRandomFileName());
        bool ownsStaging = false;
        try
        {
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsStaging = true;
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally { if (ownsStaging) { File.Delete(staged); } }
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or ObjectDisposedException;

    private sealed class WindowState(string scope, bool admitted)
    {
        internal string Scope { get; } = scope;
        internal bool Admitted { get; } = admitted;
        internal Dictionary<string, WeakReference<IPersonalizedControl>?> Controls { get; } = new(StringComparer.Ordinal);
    }
}
