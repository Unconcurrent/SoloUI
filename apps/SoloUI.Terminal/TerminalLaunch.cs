namespace SoloUI.Terminal;

internal sealed record TerminalLaunch(TerminalProfile Profile, string? ConfigPath, string? Title, TerminalCommand? Command,
    string? UserConfigPath = null, bool NewWindow = false, string? CallerDirectory = null);

internal sealed record TerminalCommand(string Executable, IReadOnlyList<string> Arguments, bool Hold,
    bool ReportsCommandEnd = false, bool PreferCompatibleReadLine = false, bool ReportsPowerShellUnc = false);
