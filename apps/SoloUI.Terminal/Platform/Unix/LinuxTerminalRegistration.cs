using System.ComponentModel;
using System.Diagnostics;

namespace SoloUI.Terminal.Platform.Unix;

internal sealed class LinuxTerminalRegistration : TerminalRegistration
{
    private const string _id = "soloterm.desktop";
    private const string _turnedOff = "X-SoloTerm-TerminalRegistration=disabled";
    private const string _desktopName = "Name=Sologub's Terminal";
    private readonly string _entry;
    private readonly string _backup;
    private readonly string[] _entries;
    private readonly XdgTerminalPreference _preference;
    private readonly string? _xdg;
    private readonly string? _kread;
    private readonly string? _kcm;

    private LinuxTerminalRegistration(string data, string config, string[] otherData, string[] desktops, string? xdg,
        string? kread, string? kcm)
    {
        _entry = Entry(data);
        _backup = _entry + ".soloterm-previous";
        _entries = [_entry, .. otherData.Select(Entry)];
        var prefix = desktops.FirstOrDefault();
        string name = prefix is { Length: > 0 } && prefix.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? prefix.ToLowerInvariant() + "-xdg-terminals.list" : "xdg-terminals.list";
        _preference = new(Path.Combine(config, name));
        _xdg = xdg;
        _kread = kread;
        _kcm = kcm;
    }

    internal static LinuxTerminalRegistration? Create()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(home)) { return null; }
        var desktops = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);
        bool kde = desktops.Contains("KDE", StringComparer.OrdinalIgnoreCase);
        string? xdg = Find("xdg-terminal-exec");
        string? kread = kde ? Find("kreadconfig6") ?? Find("kreadconfig5") : null;
        string? kcm = kde ? Find("kcmshell6") ?? Find("kcmshell5") : null;
        if (kread is null && xdg is null) { return null; }
        var data = UserPath("XDG_DATA_HOME", Path.Combine(home, ".local", "share"));
        var config = UserPath("XDG_CONFIG_HOME", Path.Combine(home, ".config"));
        var other = (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") ?? "/usr/local/share:/usr/share")
            .Split(':', StringSplitOptions.RemoveEmptyEntries).Where(Path.IsPathFullyQualified).ToArray();
        return new LinuxTerminalRegistration(data, config, other, desktops, xdg, kread, kcm);
    }

    internal override string ChooseText => _kread is null ? "Make default terminal" : base.ChooseText;

    internal override async ValueTask<RegistrationState> ReadAsync()
    {
        var path = _entries.FirstOrDefault(File.Exists);
        if (path is null) { return Executable is null ? RegistrationState.Unavailable : RegistrationState.Unregistered; }
        if (!IsSoloTerm(await File.ReadAllLinesAsync(path).ConfigureAwait(false))) { return RegistrationState.Unavailable; }
        if (IsDisabled()) { return RegistrationState.Unregistered; }
        bool selected = _kread is not null
            ? await IsKdeSelectedAsync().ConfigureAwait(false)
            : await SelectedXdgAsync().ConfigureAwait(false) == _id;
        return selected ? RegistrationState.Selected : RegistrationState.Registered;
    }

    internal override async ValueTask<RegistrationState> RegisterAsync()
    {
        if (IsDisabled())
        {
            if (File.Exists(_backup)) { File.Move(_backup, _entry, overwrite: true); }
            else { File.Delete(_entry); }
        }
        if (!_entries.Any(File.Exists) && Executable is { } executable)
        {
            using var template = typeof(LinuxTerminalRegistration).Assembly.GetManifestResourceStream(_id)!;
            using var text = new StreamReader(template);
            var lines = new List<string>();
            while (await text.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lines.Add(line switch
                {
                    "Exec=soloterm" => "Exec=" + DesktopCommand(executable),
                    "TryExec=soloterm" => "TryExec=" + DesktopString(executable),
                    _ => line,
                });
            }
            Replace(_entry, lines);
        }
        return await ReadAsync().ConfigureAwait(false);
    }

    internal override async ValueTask<RegistrationState> RemoveAsync()
    {
        var status = await ReadAsync().ConfigureAwait(false);
        if (status is RegistrationState.Unavailable or RegistrationState.Unregistered) { return status; }
        if (_kread is not null && status == RegistrationState.Selected) { return RegistrationState.ChooseAnother; }

        var path = _entries.First(File.Exists);
        var original = await File.ReadAllLinesAsync(path).ConfigureAwait(false);
        if (!IsSoloTerm(original)) { return RegistrationState.Unavailable; }
        var direct = original.Where(line => !line.StartsWith("X-TerminalArg", StringComparison.Ordinal))
            .Select(line => line.StartsWith("Categories=", StringComparison.Ordinal)
                ? line.Replace("TerminalEmulator;", "", StringComparison.Ordinal) : line);
        if (path == _entry) { File.Move(_entry, _backup); }
        try
        {
            Replace(_entry, [.. direct, _turnedOff]);
            _preference.Remove();
        }
        catch
        {
            if (path == _entry) { File.Move(_backup, _entry, overwrite: true); }
            else { File.Delete(_entry); }
            throw;
        }
        return RegistrationState.Unregistered;
    }

    internal override async ValueTask<string> OpenChooserAsync()
    {
        if (_kread is not null)
        {
            if (_kcm is null) { return "Open System Settings → Default Applications → Terminal Emulator."; }
            using var process = Start(_kcm, ["kcm_componentchooser"]);
            return "Choose the terminal emulator in KDE Default Applications.";
        }
        if (_xdg is null) { return "This desktop has no supported default terminal setting."; }
        var state = await ReadAsync().ConfigureAwait(false);
        if (state == RegistrationState.Selected) { return "SoloTerm is already the default terminal."; }
        if (state is RegistrationState.Unavailable or RegistrationState.Unregistered)
        {
            return "Register SoloTerm before selecting it as the default.";
        }
        var previous = _preference.Read();
        var updated = _preference.Select(previous);
        bool selected = false;
        try { selected = await SelectedXdgAsync().ConfigureAwait(false) == _id; }
        finally
        {
            if (!selected) { _preference.UndoSelection(previous, updated); }
        }
        if (selected) { return "SoloTerm is the default terminal."; }
        return "The desktop kept its existing default terminal.";
    }

    private bool IsDisabled() => File.Exists(_entry) && File.ReadLines(_entry).Contains(_turnedOff);

    private static bool IsSoloTerm(string[] entry) => entry.Contains(_desktopName) && entry.Contains("Icon=soloterm");

    private async Task<bool> IsKdeSelectedAsync()
    {
        string service = await ReadKdeAsync("TerminalService").ConfigureAwait(false);
        if (service.Length > 0) { return service is _id or "soloterm"; }
        string executable = await ReadKdeAsync("TerminalApplication").ConfigureAwait(false);
        return Path.GetFileName(executable.Trim('"')) == "soloterm";
    }

    private Task<string> ReadKdeAsync(string key) =>
        ReadCommandAsync(_kread!, ["--file", "kdeglobals", "--group", "General", "--key", key], requireSuccess: true);

    private Task<string> SelectedXdgAsync() => ReadCommandAsync(_xdg!, ["--print-id"]);

    private static async Task<string> ReadCommandAsync(string program, string[] args, bool requireSuccess = false)
    {
        using var child = Start(program, args, read: true);
        var output = child.StandardOutput.ReadToEndAsync();
        await child.WaitForExitAsync().ConfigureAwait(false);
        if (requireSuccess && child.ExitCode != 0)
        {
            throw new IOException($"Could not read the KDE terminal preference ({child.ExitCode}).");
        }
        return child.ExitCode == 0 ? (await output.ConfigureAwait(false)).Trim() : "";
    }

    private static Process Start(string program, string[] args, bool read = false)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = read };
        foreach (var argument in args) { start.ArgumentList.Add(argument); }
        return Process.Start(start) ?? throw new Win32Exception($"Could not start {Path.GetFileName(program)}.");
    }

    private static void Replace(string file, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string pending = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllLines(pending, lines);
            File.Move(pending, file, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    private static string? Find(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
        .Where(Path.IsPathFullyQualified).Select(path => Path.Combine(path, name)).FirstOrDefault(File.Exists);

    private static string Entry(string root) => Path.Combine(root, "applications", _id);

    private static string? Executable => Environment.ProcessPath is { } path &&
        Path.GetFileName(path) is "soloterm" or "SoloUI.Terminal" ? path : null;

    private static string DesktopString(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string DesktopCommand(string path)
    {
        string quoted = path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);
        return DesktopString("\"" + quoted + "\"");
    }

    private static string UserPath(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { } path && Path.IsPathFullyQualified(path) ? path : fallback;
}
