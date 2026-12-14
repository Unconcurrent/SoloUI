using System.Security.Principal;
using System.Text;
using SoloUI.Terminal.Session;

namespace SoloUI.Terminal.Configuration;

internal static class TerminalShellActivity
{
    // The descriptor survives exec and gives the interactive Bash its startup script without a loose package file.
    private const string _bashBootstrap = """
        export SOLOTERM_BASH_HISTORY="$2"
        exec "$BASH" --rcfile /dev/fd/9 -i 9<<<"$1"
        """;
    private const string _zshBootstrap = """
        if [ "${ZDOTDIR+x}" ]; then
            export SOLOTERM_ZSH_USER_DOTDIR="$ZDOTDIR"
        else
            unset SOLOTERM_ZSH_USER_DOTDIR
        fi
        export ZDOTDIR="$2"
        export SOLOTERM_ZSH_APPLE_STARTUP="$3"
        export SOLOTERM_ZSH_HISTORY="$4"
        shell=$1
        shift 4
        exec "$shell" "$@"
        """;
    private static readonly Lazy<string> _bash = new(() => ReadScript("shell-activity.bash"));
    private static readonly Lazy<string> _fish = new(() => ReadScript("shell-activity.fish"));
    private static readonly Lazy<string> _powerShell = new(() => ReadScript("shell-activity.ps1"));
    private static readonly Lazy<string> _encodedPowerShell = new(() => EncodePowerShell(_powerShell.Value));

    internal static TerminalCommand Prepare(TerminalCommand command, string? historyPath, out string? notice)
    {
        notice = null;
        string name = Path.GetFileNameWithoutExtension(command.Executable);
        if (name.Equals("bash", StringComparison.OrdinalIgnoreCase) &&
            command.Arguments.All(static arg => arg == "-i"))
        {
            return command with
            {
                Arguments = ["--noprofile", "--norc", "-p", "-c", _bashBootstrap, "soloterm", _bash.Value,
                    Path.ChangeExtension(historyPath, SessionGroup.BashHistoryExtension) ?? ""],
                ReportsCommandEnd = true,
            };
        }
        if ((name.Equals("powershell", StringComparison.OrdinalIgnoreCase) || name.Equals("pwsh", StringComparison.OrdinalIgnoreCase)) &&
            command.Arguments.All(static arg => arg.Equals("-NoLogo", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-NoProfile", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-Interactive", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-i", StringComparison.OrdinalIgnoreCase) || arg.Equals("-Login", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-l", StringComparison.OrdinalIgnoreCase)))
        {
            return command with
            {
                Arguments = [.. command.Arguments, "-NoExit", "-EncodedCommand", PowerShellBootstrap(historyPath)],
                ReportsCommandEnd = true,
                ReportsPowerShellUnc = OperatingSystem.IsWindows(),
            };
        }
        if (!OperatingSystem.IsWindows())
        {
            if (name.Equals("fish", StringComparison.OrdinalIgnoreCase) && command.Arguments.All(static arg => arg == "-i"))
            {
                return PrepareFish(command, historyPath, out notice);
            }
            if (name.Equals("zsh", StringComparison.OrdinalIgnoreCase) && command.Arguments.All(static arg => arg is "-i" or "-l"))
            {
                var hookDirectory = Path.Combine(AppContext.BaseDirectory, "shell-integration", "zsh");
                bool login = command.Arguments.Contains("-l");
                if (File.Exists(Path.Combine(hookDirectory, ".zshenv")) &&
                    File.Exists(Path.Combine(hookDirectory, ".zshrc")) &&
                    (!login || File.Exists(Path.Combine(hookDirectory, ".zprofile"))))
                {
                    IReadOnlyList<string> arguments = command.Arguments.Count == 0 ? ["-i"] : command.Arguments;
                    string appleStartup = OperatingSystem.IsMacOS() && command.Executable == "/bin/zsh" ? "1" : "0";
                    return command with
                    {
                        Executable = "/bin/sh",
                        Arguments = ["-c", _zshBootstrap, "soloterm", command.Executable, hookDirectory, appleStartup,
                            Path.ChangeExtension(historyPath, SessionGroup.ZshHistoryExtension) ?? "", .. arguments],
                        ReportsCommandEnd = true,
                    };
                }
            }
        }
        return command;
    }

    private static TerminalCommand PrepareFish(TerminalCommand command, string? historyPath, out string? notice)
    {
        notice = null;
        string? session = null;
        if (historyPath is not null)
        {
            try
            {
                session = FishHistory.Prepare(historyPath, out bool waitingForSource);
                if (waitingForSource)
                {
                    notice = "Earlier Fish history is unavailable. New commands are saved here. " +
                        "Reopen the pane when the previous data home returns.";
                }
            }
            catch (Exception error) when (SessionWorkspace.IsFileError(error))
            {
                session = "''";
                notice = "Could not open saved Fish history. " + error.Message +
                    " Commands in the default Fish history will stay in this shell.";
            }
        }
        return command with { Arguments = [.. command.Arguments, "-C", FishBootstrap(session)], ReportsCommandEnd = true };
    }

    private static string FishBootstrap(string? session)
    {
        if (session is null) { return _fish.Value; }
        return $"""
            if not set -q fish_private_mode
                if not set -q fish_history; or contains -- "$fish_history" fish default
                    set -g fish_history {session}
                end
            end

            """ + _fish.Value;
    }

    private static string PowerShellBootstrap(string? historyPath)
    {
        if (historyPath is null) { return _encodedPowerShell.Value; }
        string? account = ReadHistoryAccount();
        if (string.IsNullOrEmpty(account)) { return _encodedPowerShell.Value; }
        return EncodePowerShell($"$__SoloTermHistoryPath = '{historyPath.Replace("'", "''", StringComparison.Ordinal)}'\n" +
            $"$__SoloTermHistoryAccount = '{account.Replace("'", "''", StringComparison.Ordinal)}'\n" + _powerShell.Value);
    }

    private static string? ReadHistoryAccount()
    {
        if (!OperatingSystem.IsWindows()) { return Environment.UserName; }
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    private static string EncodePowerShell(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

    private static string ReadScript(string name)
    {
        using var stream = typeof(TerminalShellActivity).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
