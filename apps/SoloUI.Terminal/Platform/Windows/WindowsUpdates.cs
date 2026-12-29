using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace SoloUI.Terminal.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsUpdates : IUpdateInstallation, IDisposable
{
    private readonly WindowsUpdateLaunchBoundary _launch = new();
    private static readonly Lazy<string> _command = new(() =>
    {
        using var script = typeof(WindowsUpdates).Assembly.GetManifestResourceStream("soloterm.update-setup.ps1")
            ?? throw new InvalidOperationException("The Windows update coordinator resource is missing.");
        using var reader = new StreamReader(script);
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd()));
    });

    public ReleaseTarget Target { get; } = new("windows", "x64", ReadRuntime());
    public Version? InstalledVersion => ReadInstalledVersion();
    public string CacheDirectory => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoloTerm", "updates", Target.Runtime);
    public bool IsApplying
    {
        get
        {
            using var activation = new Mutex(false, @"Global\SoloTerm.Update.Activation");
            try { if (!activation.WaitOne(0)) { return true; } }
            catch (AbandonedMutexException) { }
            activation.ReleaseMutex();
            return false;
        }
    }

    internal static WindowsUpdates? TryCreate() => ReadInstalledVersion() is null ? null : new();
    public Task PrepareExitAsync() => _launch.PrepareAsync();
    public void CancelExitPreparation() => _launch.Cancel();
    public void ReleaseExitBoundary() => Dispose();
    public void Dispose() => _launch.Dispose();

    private static string ReadRuntime() => File.ReadAllText(
        System.IO.Path.Combine(AppContext.BaseDirectory, ".soloterm-line")).Trim() == "self-contained"
        ? "native-aot" : "framework-dependent";

    public async Task VerifyAsync(string path, Version version, CancellationToken token)
    {
        using var package = new Package(path, version);
        await package.VerifyAsync(token).ConfigureAwait(false);
    }

    public async Task HandOffAsync(string path, Version version)
    {
        using var package = new Package(path, version);
        package.Hold();
        await package.HandOffAsync().ConfigureAwait(false);
        _launch.Transfer();
    }

    private static Version? ReadInstalledVersion()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) { return null; }
        string release = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(release, ".soloterm-release"))) { return null; }
        string lineFile = Path.Combine(release, ".soloterm-line");
        if (!File.Exists(lineFile)) { return null; }
        string line = File.ReadAllText(lineFile).Trim();
        if (line is not ("self-contained" or "framework-dependent")) { return null; }
        using var localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = localMachine.OpenSubKey(@"SOFTWARE\SoloUI\SoloTerm");
        return key?.GetValue("Installation") is string[] { Length: > 0 } installed &&
            string.Equals(release, Path.TrimEndingDirectorySeparator(installed[0]), StringComparison.OrdinalIgnoreCase) &&
            StableReleaseFeed.TryReadVersion(Program.ReleaseVersion, out var version) ? version : null;
    }

    internal sealed class Package(string path, Version version) : IDisposable
    {
        internal string Path { get; } = path;
        private FileStream? _lease;

        internal void Hold() => _lease = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);

        internal async Task VerifyAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var process = StartProcess(install: false);
            try
            {
                string error = await process.StandardError.ReadToEndAsync(token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                if (process.ExitCode != 0)
                {
                    throw new InvalidDataException(error.Length == 0 ? "Windows could not verify the SoloTerm installer." : error.Trim());
                }
            }
            catch (OperationCanceledException)
            {
                StopHelper(process);
                throw;
            }
        }

        internal async Task HandOffAsync()
        {
            var lease = _lease ?? throw new InvalidOperationException("The verified SoloTerm installer is not held.");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var helper = StartProcess(install: true);
            try
            {
                if (await helper.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false) != "ready")
                {
                    throw new IOException("The Windows update coordinator did not accept the installer.");
                }
            }
            catch
            {
                StopHelper(helper);
                throw;
            }

            lease.Dispose();
            _lease = null;
        }

        private Process StartProcess(bool install)
        {
            var start = new ProcessStartInfo
            {
                FileName = System.IO.Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = !install,
                RedirectStandardOutput = install,
            };
            foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", _command.Value })
            {
                start.ArgumentList.Add(arg);
            }
            // The module path of PowerShell 7 keeps Windows PowerShell from loading its own modules.
            _ = start.Environment.Remove("PSModulePath");
            start.Environment["SOLOTERM_UPDATE_SETUP"] = Path;
            start.Environment["SOLOTERM_UPDATE_VERSION"] = version.ToString(3);
            start.Environment["SOLOTERM_UPDATE_MODE"] = install ? "install" : "verify";
            if (install)
            {
                string cache = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(Path))!;
                start.Environment["SOLOTERM_UPDATE_LAUNCH_ADMISSION"] = WindowsUpdateLaunchBoundary.Admission;
                start.Environment["SOLOTERM_UPDATE_LAUNCH_PREFIX"] = WindowsUpdateLaunchBoundary.ReadyPrefix;
                start.Environment["SOLOTERM_UPDATE_READY"] = System.IO.Path.Combine(cache, "ready");
                string attempt = System.IO.Path.Combine(cache, "activation-attempt");
                start.Environment["SOLOTERM_UPDATE_PREVIOUS_ATTEMPT"] = File.Exists(attempt) ? File.ReadAllText(attempt) : string.Empty;
                using var owner = Process.GetCurrentProcess();
                start.Environment["SOLOTERM_UPDATE_OWNER"] = owner.Id.ToString(CultureInfo.InvariantCulture);
                start.Environment["SOLOTERM_UPDATE_OWNER_START"] =
                    owner.StartTime.ToUniversalTime().ToFileTimeUtc().ToString(CultureInfo.InvariantCulture);
            }
            return Process.Start(start) ?? throw new IOException("Could not start Windows PowerShell for the update.");
        }

        private static void StopHelper(Process process)
        {
            try { process.Kill(); }
            catch (Exception failure) when (failure is InvalidOperationException or Win32Exception) { }
        }

        public void Dispose()
        {
            _lease?.Dispose();
            _lease = null;
        }
    }
}
