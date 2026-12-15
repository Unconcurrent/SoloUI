using System.Security.Cryptography;
using System.Text;

namespace SoloUI.Terminal.Session;

internal static class SessionRecovery
{
    internal static string Location(TerminalLaunch launch)
    {
        string scope = launch.ConfigPath ?? launch.UserConfigPath ?? "default";
        if (OperatingSystem.IsWindows()) { scope = scope.ToUpperInvariant(); }
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoloTerm", "Running", key);
    }

    internal static void Claim(TerminalWindow[] windows)
    {
        if (TerminalFaults.Current?.Recovery is not { } directory || !Directory.Exists(directory)) { return; }
        try
        {
            foreach (string path in Directory.GetFiles(directory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var id)) { continue; }
                if (!windows.Any(window => window.Reconnect(id))) { windows[0].AddRecoveredPane(id); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            TerminalFaults.Current?.Refuse(error, "recovery");
        }
    }
}
