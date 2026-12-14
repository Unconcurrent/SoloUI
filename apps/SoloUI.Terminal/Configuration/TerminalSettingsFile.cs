using System.Drawing;
using System.Globalization;
using System.Text;

namespace SoloUI.Terminal.Configuration;

internal sealed class TerminalSettingsFile
{
    private static readonly Encoding[] _encodings =
    [
        new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
        new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true), new UTF8Encoding(true, true),
    ];
    private static readonly Encoding _utf8 = new UTF8Encoding(false, true);
    private readonly byte[] _bytes;
    private readonly Encoding _encoding;
    private readonly int _preambleLength;
    private readonly string _text;
    private readonly string _target;

    private TerminalSettingsFile(string path, string target, byte[] bytes)
    {
        Path = path;
        _target = target;
        _bytes = bytes;
        _encoding = _utf8;
        foreach (var encoding in _encodings)
        {
            var preamble = encoding.Preamble;
            if (!bytes.AsSpan().StartsWith(preamble)) { continue; }
            _encoding = encoding;
            _preambleLength = preamble.Length;
            break;
        }
        _text = _encoding.GetString(bytes.AsSpan(_preambleLength));
    }

    internal string Path { get; }

    internal static TerminalSettingsFile Load(string path)
    {
        string target = ResolveTarget(path);
        try { return new(path, target, File.ReadAllBytes(target)); }
        catch (FileNotFoundException) { return new(path, target, []); }
        catch (DirectoryNotFoundException) { return new(path, target, []); }
    }

    internal TerminalProfile ReadProfile()
    {
        using var text = new StringReader(_text);
        return TerminalProfileLoader.Read(text, Path, TextWriter.Null);
    }

    internal void SaveFont(string family) => Save([Edit.Font(family)]);

    internal void Save(IReadOnlyList<Edit> changes)
    {
        if (changes.Count == 0) { return; }

        RequireSameTarget(ResolveTarget(Path));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_target)!);
        using var save = new FileStream(_target + ".saving", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 1, FileOptions.DeleteOnClose);
        var current = Load(Path);
        RequireSameTarget(current._target);
        RequireSameShortcutSources(current, changes);

        var replacements = new List<(Line Line, string Text)>(changes.Count);
        foreach (var edit in changes)
        {
            var latest = current.Find(edit);
            if (Find(edit).Text != latest.Text)
            {
                string field = edit.TabDirectory?.Path ?? edit.CommandId ?? edit.Key;
                throw new IOException($"'{field}' changed in the file. Reopen the editor before saving.");
            }
            replacements.Add((latest, $"{edit.Key} = {edit.Value}"));
        }

        var output = new StringBuilder(current._text);
        foreach (var entry in replacements.OrderByDescending(item => item.Line.Start))
        {
            if (entry.Line.Start < 0)
            {
                var newline = current.NewLine();
                if (output.Length > 0 && output[^1] is not ('\r' or '\n')) { output.Append(newline); }
                output.Append(entry.Text).Append(newline);
            }
            else
            {
                output.Remove(entry.Line.Start, entry.Line.Text!.Length).Insert(entry.Line.Start, entry.Text);
            }
        }
        current.Publish(output.ToString());
    }

    private void RequireSameShortcutSources(TerminalSettingsFile current, IReadOnlyList<Edit> changes)
    {
        if (!changes.Any(edit => edit.CommandId is not null)) return;
        var before = ReadProfile().Actions;
        var after = current.ReadProfile().Actions;
        foreach (var edit in changes)
        {
            if (edit.CommandId is not { } id) continue;
            var (_, setting) = TerminalShortcutOverride.Read(edit.Value);
            var chords = setting.Defaults
                ? before.Candidates(id).Where(binding => binding.Origin == "Platform default").Select(binding => binding.Chord)
                : setting.Chords.AsEnumerable();
            if (!before.Candidates(id).SequenceEqual(after.Candidates(id)) ||
                !before.Effective(id).ToHashSet().SetEquals(after.Effective(id)) ||
                chords.Any(chord => before.Resolve(chord) != after.Resolve(chord)))
            {
                throw new IOException($"Bindings affecting '{id}' changed in the file. Reopen Settings before saving.");
            }
        }
    }

    private Line Find(Edit edit)
    {
        Line found = new(-1, null);
        int start = 0;
        while (start < _text.Length)
        {
            var remaining = _text.AsSpan(start);
            int end = remaining.IndexOfAny('\r', '\n');
            var line = end < 0 ? remaining : remaining[..end];
            var (name, raw) = TerminalProfileLoader.Split(line);
            if (name.SequenceEqual(edit.Key) && edit.Matches(TerminalProfileLoader.SettingValue(raw)))
            {
                found = new(start, line.ToString());
            }
            start += line.Length;
            if (start < _text.Length && _text[start] == '\r') { start++; }
            if (start < _text.Length && _text[start] == '\n') { start++; }
        }
        return found;
    }

    internal readonly record struct Edit(string Key, string Value, int PaletteIndex = -1, string? CommandId = null,
        TabNameDirectory? TabDirectory = null)
    {
        internal static Edit Shortcut(string commandId, TerminalShortcutOverride value) =>
            new("shortcut", $"{commandId} {value.ConfigText}", CommandId: commandId);

        internal static Edit TabName(TabNameDirectory directory, string? name) =>
            new("tab-name", DirectoryTabNames.Format(directory, name), TabDirectory: directory);

        internal static Edit Font(string family) => Quoted("font_family", family, "Choose a valid font family.");

        internal static Edit FontSize(float points) => new("font_size", points.ToString(CultureInfo.InvariantCulture));

        internal static Edit Quoted(string key, string value, string invalidMessage)
        {
            if (string.IsNullOrWhiteSpace(value) || value.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            {
                throw new FormatException(invalidMessage);
            }
            var quoted = value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal);
            return new(key, $"\"{quoted}\"");
        }

        internal static Edit Rgb(string key, in Color value, int index)
        {
            string rgb = $"#{value.ToArgb() & 0xffffff:X6}";
            return index < 0 ? new(key, rgb) : new(key, FormattableString.Invariant($"{index}={rgb}"), index);
        }

        internal bool Matches(ReadOnlySpan<char> value)
        {
            try
            {
                if (PaletteIndex >= 0) { return TerminalProfileLoader.ReadPaletteEntry(value).Index == PaletteIndex; }
                switch (Key)
                {
                    case "tab-name":
                        return TabDirectory is { } directory &&
                            TabNameDirectory.Comparer.Equals(directory, DirectoryTabNames.ReadEntry(value).Directory);
                    case "shortcut": return TerminalShortcutOverride.Read(value).Id == CommandId;
                    case "font_family": _ = TerminalProfileLoader.ReadFontFamily(value); break;
                    case "font_size": return TerminalProfileLoader.TryReadFontSizePoints(value, out _);
                    case "background-opacity" or "background-blur": _ = TerminalProfileLoader.ReadBackdropPercent(Key, value); break;
                    case "exit_behavior" or "new_launch_behavior" or "default_shell":
                    case "starting_directory_mode" or "starting_directory":
                        break;
                    default: _ = TerminalProfileLoader.ReadColor(Key, value); break;
                }
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }

    private string NewLine()
    {
        var index = _text.AsSpan().IndexOfAny('\r', '\n');
        if (index < 0) { return Environment.NewLine; }
        if (_text[index] == '\n') { return "\n"; }
        return index + 1 < _text.Length && _text[index + 1] == '\n' ? "\r\n" : "\r";
    }

    private void Publish(string text)
    {
        var temporary = _target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(_bytes.AsSpan(0, _preambleLength));
                file.Write(_encoding.GetBytes(text));
            }
            var current = Load(Path);
            RequireSameTarget(current._target);
            if (!current._bytes.AsSpan().SequenceEqual(_bytes))
            {
                throw new IOException("The settings file changed during Save. Try again.");
            }
            File.Move(temporary, _target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void RequireSameTarget(string target)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(_target, target, comparison))
        {
            throw new IOException("The settings link now points to a different file. Reopen Settings before saving.");
        }
    }

    private static string ResolveTarget(string path)
    {
        FileInfo file = new(path);
        if (file.LinkTarget is not null)
        {
            var target = file.ResolveLinkTarget(returnFinalTarget: true)
                ?? throw new IOException("The settings link changed while it was being resolved.");
            file = new FileInfo(target.FullName);
        }
        return System.IO.Path.Combine(ResolveDirectory(file.Directory!), file.Name);
    }

    private static string ResolveDirectory(DirectoryInfo directory)
    {
        if (directory.LinkTarget is not null)
        {
            var target = directory.ResolveLinkTarget(returnFinalTarget: true)
                ?? throw new IOException("The settings directory link changed while it was being resolved.");
            directory = new DirectoryInfo(target.FullName);
        }
        return directory.Parent is { } parent ? System.IO.Path.Combine(ResolveDirectory(parent), directory.Name) : directory.FullName;
    }

    private readonly record struct Line(int Start, string? Text);
}
