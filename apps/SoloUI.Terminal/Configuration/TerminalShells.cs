using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using SoloUI.Terminal.Platform.MacOS;
using SoloUI.Terminal.Platform.Windows;

namespace SoloUI.Terminal.Configuration;

internal sealed record ShellChoice(string Id, string Title, TerminalCommand Command);

internal static class TerminalShells
{
    internal const string Default = "default";
    internal const string Profile = "profile";
    private const string _wslPrefix = "wsl:";

    internal static async ValueTask<List<ShellChoice>> ListAsync(CancellationToken cancellation)
    {
        var choices = BuiltIns();
        if (OperatingSystem.IsWindows() && WslPath() is { } wsl)
        {
            foreach (string name in await DistributionsAsync(wsl, cancellation).ConfigureAwait(false))
            {
                choices.Add(new(_wslPrefix + name, $"WSL ({name})", new(wsl, ["--distribution", name], false)));
            }
        }
        return choices;
    }

    internal static async ValueTask<(TerminalCommand Command, string? Notice, string? Title)> ResolveAsync(
        TerminalProfile profile, CancellationToken cancellation, string? historyPath = null)
    {
        var selected = profile.DefaultShell;
        if ((selected is null or Profile) && profile.Shell is { } executable)
        {
            var command = new TerminalCommand(executable, profile.ShellArguments ?? InteractiveArguments(executable), false);
            return Prepare(command, historyPath, Path.GetFileName(executable));
        }

        var available = selected?.StartsWith(_wslPrefix, StringComparison.Ordinal) == true
            ? await ListAsync(cancellation).ConfigureAwait(false) : BuiltIns();
        var fallback = available[0];
        if (selected is null or Default) { return Prepare(fallback, historyPath); }
        foreach (var choice in available)
        {
            if (choice.Id.Equals(selected, StringComparison.Ordinal)) { return Prepare(choice, historyPath); }
        }
        string notice = $"The saved shell '{selected}' is unavailable. Started {fallback.Title}.";
        return Prepare(fallback, historyPath, notice);
    }

    private static string Caption(ShellChoice shell) => shell.Id switch
    {
        "system" or "sh" => "SoloTerm",
        "windows-powershell" => "PowerShell",
        _ => shell.Title,
    };

    private static (TerminalCommand Command, string? Notice, string? Title) Prepare(ShellChoice shell, string? historyPath,
        string? notice = null) =>
        Prepare(shell.Command with { PreferCompatibleReadLine = shell.Id == "windows-powershell" }, historyPath, Caption(shell), notice);

    private static (TerminalCommand Command, string? Notice, string? Title) Prepare(TerminalCommand command, string? historyPath,
        string? title, string? notice = null)
    {
        var prepared = TerminalShellActivity.Prepare(command, historyPath, out string? historyNotice);
        return (prepared, notice is null ? historyNotice : historyNotice is null ? notice : notice + " " + historyNotice, title);
    }

    internal static List<ShellChoice> BuiltIns()
    {
        var choices = new List<ShellChoice>();
        if (OperatingSystem.IsWindows())
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var powerShell = Path.Combine(programs, "PowerShell");
            Add("pwsh", "PowerShell 7", FirstExecutable(Path.Combine(powerShell, "7", "pwsh.exe"), FindOnPath("pwsh.exe")));
            // Wine supplies a Windows PowerShell stub that cannot start an interactive shell.
            if (!WindowsPseudoConsole.UsesWineConsole)
            {
                Add("windows-powershell", "Windows PowerShell", FirstExecutable(
                    Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")));
            }
            Add("pwsh-preview", "PowerShell Preview", FirstExecutable(Path.Combine(powerShell, "7-preview", "pwsh.exe")));
            Add("cmd", "Command Prompt", FirstExecutable(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
            Add("git-bash", "Git Bash", FirstExecutable(Path.Combine(programs, "Git", "bin", "bash.exe"),
                GitBashBeside(FindOnPath("git.exe"))), ["-i"]);
            if (choices.Count == 0)
            {
                choices.Add(new("cmd", "Command Prompt", new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), [], false)));
            }
        }
        else
        {
            string? loginShell = OperatingSystem.IsMacOS() ? FirstExecutable(MacLoginShell.Read()) : null;
            Add("system", "System shell", loginShell);
            Add("bash", "Bash", FirstExecutable("/bin/bash", FindOnPath("bash")));
            if (loginShell is null) { Add("system", "System shell", FirstExecutable(Environment.GetEnvironmentVariable("SHELL"))); }
            Add("zsh", "Zsh", FirstExecutable("/bin/zsh", FindOnPath("zsh")));
            Add("fish", "Fish", FindOnPath("fish"));
            if (choices.Count == 0) { choices.Add(new("sh", "System shell", new("/bin/sh", InteractiveArguments("/bin/sh"), false))); }
            Add("pwsh", "PowerShell 7", FirstExecutable(FindOnPath("pwsh"),
                OperatingSystem.IsMacOS() ? "/opt/homebrew/bin/pwsh" : "/usr/bin/pwsh", "/usr/local/bin/pwsh"));
        }
        return choices;

        void Add(string id, string title, string? path, IReadOnlyList<string>? arguments = null)
        {
            if (path is not null) { choices.Add(new(id, title, new(path, arguments ?? InteractiveArguments(path), false))); }
        }
    }

    private static IReadOnlyList<string> InteractiveArguments(string executable)
    {
        if (OperatingSystem.IsWindows()) { return []; }
        return OperatingSystem.IsMacOS() && string.Equals(Path.GetFileName(executable), "zsh", StringComparison.OrdinalIgnoreCase)
            ? ["-l", "-i"] : ["-i"];
    }

    private static string? GitBashBeside(string? git)
    {
        if (git is null || Path.GetDirectoryName(Path.GetDirectoryName(git)) is not { } root) { return null; }
        return Path.Combine(root, "bin", "bash.exe");
    }

    private static string? FindOnPath(string name)
    {
        foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = part.Trim('"');
            if (!Path.IsPathFullyQualified(directory)) { continue; }
            if (FirstExecutable(Path.Combine(directory, name)) is { } found) { return found; }
        }
        return null;
    }

    private static string? FirstExecutable(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
        {
            if (candidate is null || !Path.IsPathFullyQualified(candidate) || !File.Exists(candidate)) { continue; }
            if (OperatingSystem.IsWindows()) { return candidate; }
            try
            {
                const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                if ((File.GetUnixFileMode(candidate) & execute) != 0) { return candidate; }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static string? WslPath() => FirstExecutable(Path.Combine(Environment.SystemDirectory, "wsl.exe"));

    private static async Task<string[]> DistributionsAsync(string wsl, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var start = new ProcessStartInfo(wsl)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add("--list");
        start.ArgumentList.Add("--quiet");
        using var output = new MemoryStream();
        try
        {
            using var process = Process.Start(start);
            if (process is null) { return []; }
            try
            {
                await process.StandardOutput.BaseStream.CopyToAsync(output, deadline.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                return process.ExitCode == 0 ? DecodeDistributions(output.ToArray()) : [];
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) { process.Kill(); } }
                catch (InvalidOperationException) { }
                cancellation.ThrowIfCancellationRequested();
                return [];
            }
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static string[] DecodeDistributions(byte[] output)
    {
        bool wide = output.AsSpan().StartsWith(Encoding.Unicode.Preamble) ||
            output.AsSpan().IndexOf("\r\0\n\0"u8) >= 0;
        return (wide ? Encoding.Unicode : Encoding.UTF8).GetString(output).TrimStart('\ufeff')
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();
    }
}
