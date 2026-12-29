namespace SoloUI.Terminal;

internal sealed record TerminalLaunch(TerminalProfile Profile, string? ConfigPath, string? Title, TerminalCommand? Command,
    string? UserConfigPath = null, bool NewWindow = false, string? CallerDirectory = null, WindowStartupIntent? Startup = null);

internal readonly record struct WindowStartupIntent(bool Minimized = false, bool NoActivate = false)
{
    internal bool KeepBackground => Minimized || NoActivate;

    internal static WindowStartupIntent? FromConsole(uint flags, ushort show)
    {
        if ((flags & 1) == 0) return null;
        return show switch
        {
            2 or 6 or 7 => new(true, true),
            4 or 8 => new(false, true),
            _ => null
        };
    }
}

internal sealed record TerminalCommand(string Executable, IReadOnlyList<string> Arguments, bool Hold,
    bool ReportsCommandEnd = false, bool PreferCompatibleReadLine = false, bool ReportsPowerShellUnc = false);
