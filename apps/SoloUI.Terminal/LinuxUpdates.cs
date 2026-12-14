using System.Runtime.InteropServices;
using SoloUI.Terminal.Platform.Unix;

namespace SoloUI.Terminal;

internal sealed class LinuxUpdates(string root, ReleaseTarget target, string? cacheHome = null) : IUpdateInstallation
{
    public ReleaseTarget Target => target;
    public string CacheDirectory => Path.Combine(cacheHome ?? CacheHome(), "soloterm", "updates", "installations", root.TrimStart('/'),
        target.Architecture, target.Runtime);
    public bool IsApplying => UnixUpdateCoordinator.IsApplying(CacheDirectory, macOS: false);
    public Task PrepareExitAsync() => Task.CompletedTask;
    public void CancelExitPreparation() { }
    public void ReleaseExitBoundary() { }
    public Version? InstalledVersion
    {
        get
        {
            string? current = new DirectoryInfo(Path.Combine(root, "current")).ResolveLinkTarget(true)?.FullName;
            if (current != Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) { return null; }
            return StableReleaseFeed.TryReadVersion(File.ReadAllText(Path.Combine(current, "soloterm-version")).Trim(),
                out var version) ? version : null;
        }
    }

    internal static LinuxUpdates? TryCreate()
    {
        var release = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        if (release.Parent is not { Name: "releases", Parent: { } root }) { return null; }
        if (root.FullName != "/usr/local/lib/soloterm" && root.FullName != UserRoot()) { return null; }
        string linePath = Path.Combine(release.FullName, "soloterm-line");
        if (!File.Exists(linePath)) { return null; }
        string runtime = File.ReadAllText(linePath).Trim();
        if (runtime is not ("native-aot" or "framework-dependent")) { return null; }
        string? architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        if (architecture is null || !File.Exists(HelperPath(root.FullName))) { return null; }
        var installation = new LinuxUpdates(root.FullName, new("linux", architecture, runtime));
        return installation.InstalledVersion is null ? null : installation;
    }

    internal static string HelperPath(string root) => root == "/usr/local/lib/soloterm"
        ? "/usr/local/libexec/soloterm-system-update" : Path.Combine(root, "update", "install.sh");

    internal static string UserRoot()
    {
        string? data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(data is not null && Path.IsPathFullyQualified(data) ? data
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"), "soloterm");
    }

    private static string CacheHome()
    {
        string? cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        return cache is not null && Path.IsPathFullyQualified(cache) ? cache
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
    }

    public Task VerifyAsync(string path, Version version, CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        ReleaseUpdate.VerifyPackage(path, version, target);
        token.ThrowIfCancellationRequested();
    }, token);

    public Task HandOffAsync(string path, Version version) =>
        UnixUpdateCoordinator.StartAsync(path, version, target, root, HelperPath(root));
}
