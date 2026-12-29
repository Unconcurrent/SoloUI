using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace SoloDB.Browser;

internal sealed partial class WindowsUpdates
{
    private const string _registration = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SoloDB.Browser_is1";
    internal const string RunningName = "SoloDB.Browser.Windows.Running";
    private const string _machineRunning = @"Global\" + RunningName;
    internal bool AllUsers { get; init; }

    internal static WindowsUpdates? Installed()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var machine = Registry.LocalMachine.OpenSubKey(_registration);
        using var user = Registry.CurrentUser.OpenSubKey(_registration);
        var scope = Detect(AppContext.BaseDirectory, machine?.GetValue("InstallLocation") as string,
            user?.GetValue("InstallLocation") as string);
        if (!scope.HasValue) return null;

        var version = typeof(WindowsUpdates).Assembly.GetName().Version!;
        return new WindowsUpdates(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("https://solodb.org/solodb-browser/"),
            MaxResponseContentBufferSize = 16384
        }, CacheDirectory(scope.Value), new(version.Major, version.Minor, version.Build))
        {
            AllUsers = scope.Value
        };
    }

    internal static bool? Detect(string folder, string? machine, string? user)
    {
        bool Matches(string? path) => path != null &&
            string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(folder),
                StringComparison.OrdinalIgnoreCase);
        if (Matches(machine)) return true;
        if (Matches(user)) return false;
        return null;
    }

    internal static string CacheDirectory(bool allUsers) => allUsers
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoloDB Browser", "MachineUpdates")
        : Path.Combine(AppContext.BaseDirectory, "SoloDB.Browser.Updates");

    internal ProcessStartInfo SetupStart(string installer) => new(installer)
    {
        UseShellExecute = AllUsers,
        Verb = AllUsers ? "runas" : "",
        ArgumentList =
        {
            AllUsers ? "/ALLUSERS" : "/CURRENTUSER",
            "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATE=1",
            "/DIR=" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
        }
    };

    // Machine installations can be running in more than one Windows session. Each
    // window only needs to hold a handle. The last handle closes before Setup starts.
    internal Mutex TrackWindow()
    {
        if (!AllUsers || !OperatingSystem.IsWindows()) return new Mutex(false, RunningName);
        if (MutexAcl.TryOpenExisting(_machineRunning, MutexRights.Synchronize, out var peer)) return peer;

        var access = new MutexSecurity();
        access.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            MutexRights.Synchronize | MutexRights.Modify, AccessControlType.Allow));
        try { return MutexAcl.Create(false, _machineRunning, out _, access); }
        catch (UnauthorizedAccessException) when (MutexAcl.TryOpenExisting(_machineRunning, MutexRights.Synchronize, out peer))
        {
            return peer;
        }
    }

    private bool HasPeer()
    {
        Mutex? peer;
        var exists = AllUsers && OperatingSystem.IsWindows()
            ? MutexAcl.TryOpenExisting(_machineRunning, MutexRights.Synchronize, out peer)
            : Mutex.TryOpenExisting(RunningName, out peer);
        peer?.Dispose();
        return exists;
    }
}
