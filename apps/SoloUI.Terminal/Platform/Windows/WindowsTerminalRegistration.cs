using System.ComponentModel;
using System.Diagnostics;

namespace SoloUI.Terminal.Platform.Windows;

internal sealed class WindowsTerminalRegistration : TerminalRegistration
{
    private static string Script => Path.Combine(AppContext.BaseDirectory, "Install-Windows.ps1");

    internal override ValueTask<RegistrationState> ReadAsync() => RunAsync("PickerStatus");

    internal override ValueTask<RegistrationState> RegisterAsync() => RunAsync("RegisterPicker");

    internal override ValueTask<RegistrationState> RemoveAsync() => RunAsync("RemovePicker");

    internal override ValueTask<string> OpenChooserAsync()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            using var settings = Process.Start(new ProcessStartInfo("ms-settings:developers") { UseShellExecute = true });
            return ValueTask.FromResult("Choose Sologub’s Terminal under Terminal in Windows Settings.");
        }

        string windowsApps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "wt.exe");
        if (!File.Exists(windowsApps))
        {
            return ValueTask.FromResult("Open Windows Terminal and choose Sologub’s Terminal under Settings → Startup.");
        }
        using var terminal = Process.Start(new ProcessStartInfo(windowsApps) { UseShellExecute = true });
        return ValueTask.FromResult("In Windows Terminal, choose Sologub’s Terminal under Settings → Startup.");
    }

    private static async ValueTask<RegistrationState> RunAsync(string operation)
    {
        if (!File.Exists(Script)) { return RegistrationState.Unavailable; }
        string powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powerShell)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", Script, "-Operation",
            operation })
        {
            start.ArgumentList.Add(argument);
        }
        // The module path of PowerShell 7 keeps Windows PowerShell from loading its own modules.
        _ = start.Environment.Remove("PSModulePath");
        using var process = Process.Start(start) ?? throw new Win32Exception("PowerShell could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0) { throw new IOException((await errors.ConfigureAwait(false)).Trim()); }
        return (await output.ConfigureAwait(false)).Trim() switch
        {
            "registered" => RegistrationState.Registered,
            "unregistered" => RegistrationState.Unregistered,
            "default" => RegistrationState.Selected,
            "choose-another" => RegistrationState.ChooseAnother,
            "unavailable" => RegistrationState.Unavailable,
            _ => throw new IOException("Could not read the Windows terminal registration."),
        };
    }
}
