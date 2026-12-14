using System.Runtime.InteropServices;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed partial class WindowsTerminalHost
{
    private const string _moduleVariable = "PSModulePath=";
    private const string _readLine = "PSReadLine";
    private const string _stockReadLine = "2.0.0";
    private const string _fixedReadLine = "2.4.5";

    private static string? PowerShellEnvironment(string executable)
    {
        string shellHome = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0");
        if (!string.Equals(executable, Path.Combine(shellHome, "powershell.exe"), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string modules = Path.Combine(AppContext.BaseDirectory, "shell-integration", "powershell", "Modules");
        if (!File.Exists(Path.Combine(modules, _readLine, _fixedReadLine, "PSReadLine.psd1"))) { return null; }

        string documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WindowsPowerShell");
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string stockModules = Path.Combine(programs, "WindowsPowerShell", "Modules");
        string stockDirectory = Path.Combine(stockModules, _readLine);
        if (!File.Exists(Path.Combine(stockDirectory, _stockReadLine, "PSReadLine.psd1"))) { return null; }

        string[] normalRoots = [Path.Combine(documents, "Modules"), stockModules, Path.Combine(shellHome, "Modules")];
        string? inherited = Environment.GetEnvironmentVariable("PSModulePath");
        var roots = string.IsNullOrEmpty(inherited)
            ? normalRoots
            : inherited.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (!roots.Contains(stockModules, StringComparer.OrdinalIgnoreCase) ||
            HasAlternativeReadLine(roots.Concat(normalRoots), stockDirectory)) { return null; }

        return EnvironmentWithModulePath(modules + Path.PathSeparator + string.Join(Path.PathSeparator, roots));
    }

    private static bool HasAlternativeReadLine(IEnumerable<string> roots, string stock)
    {
        try
        {
            foreach (string root in roots)
            {
                if (!Path.IsPathFullyQualified(root)) { return true; }
                string candidate = Path.GetFullPath(Path.Combine(root, _readLine));
                if (string.Equals(candidate, stock, StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.EnumerateFileSystemEntries(candidate).Any(path => Path.GetFileName(path) != _stockReadLine))
                    {
                        return true;
                    }
                }
                else if (Directory.Exists(candidate) || File.Exists(candidate + ".psd1") || File.Exists(candidate + ".psm1"))
                {
                    return true;
                }
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
        return false;
    }

    private static unsafe string? EnvironmentWithModulePath(string modulePath)
    {
        char* source = GetEnvironmentStrings();
        if (source is null) { return null; }
        List<string> variables = [];
        try
        {
            // Preserve all other entries, including the hidden Windows drive context variables.
            for (char* next = source; *next != 0;)
            {
                string entry = new(next);
                if (!entry.StartsWith(_moduleVariable, StringComparison.OrdinalIgnoreCase)) { variables.Add(entry); }
                next += entry.Length + 1;
            }
        }
        finally { _ = FreeEnvironmentStrings(source); }

        variables.Add(_moduleVariable + modulePath);
        variables.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join('\0', variables) + "\0\0";
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetEnvironmentStringsW")]
    private static unsafe partial char* GetEnvironmentStrings();

    [LibraryImport("kernel32.dll", EntryPoint = "FreeEnvironmentStringsW")]
    private static unsafe partial int FreeEnvironmentStrings(char* block);
}
