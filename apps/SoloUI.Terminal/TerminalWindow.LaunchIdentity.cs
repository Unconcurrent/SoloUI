using SoloUI.Platform;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private static readonly Icon _terminalIcon = LoadTerminalIcon();

    private static Icon LoadTerminalIcon()
    {
        using var source = typeof(TerminalWindow).Assembly.GetManifestResourceStream("soloterm.svg")!;
        using var reader = new StreamReader(source);
        return Icon.FromSvg(reader.ReadToEnd()).Value;
    }

    private static WindowLaunchIdentity? InstalledWindowsLaunchIdentity()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sologub's Terminal");
        string release = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string launcher = Path.Combine(root, "SoloUI.Terminal.exe");
        return string.Equals(Path.GetDirectoryName(release), Path.Combine(root, "releases"), StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(release, ".soloterm-release")) && File.Exists(launcher)
            ? new("SoloUI.SoloTerm", launcher, 101) : null;
    }
}
