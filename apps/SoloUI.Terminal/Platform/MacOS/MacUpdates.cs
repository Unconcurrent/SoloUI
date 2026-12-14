using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Xml.Linq;
using SoloUI.Terminal.Platform.Unix;

namespace SoloUI.Terminal.Platform.MacOS;

[SupportedOSPlatform("macos")]
internal sealed class MacUpdates(ReleaseTarget target) : IUpdateInstallation
{
    private const string _application = "/Applications/SoloTerm.app";
    public ReleaseTarget Target => target;
    public string CacheDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Caches", "SoloTerm", "updates", target.Architecture, target.Runtime);
    public bool IsApplying => UnixUpdateCoordinator.IsApplying(CacheDirectory, macOS: true);
    public Task PrepareExitAsync() => Task.CompletedTask;
    public void CancelExitPreparation() { }
    public void ReleaseExitBoundary() { }
    public Version? InstalledVersion
    {
        get
        {
            var executable = new FileInfo(Path.Combine(_application, "Contents", "MacOS", "SoloUI.Terminal"));
            string active = executable.ResolveLinkTarget(true)?.FullName ?? executable.FullName;
            if (Path.GetDirectoryName(active) != Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) { return null; }
            string contents = Path.GetDirectoryName(Path.GetDirectoryName(active))!;
            var document = XDocument.Load(Path.Combine(contents, "Info.plist"));
            var fields = document.Root?.Element("dict");
            string? identity = fields?.Elements("key").FirstOrDefault(key => key.Value == "CFBundleIdentifier")?
                .ElementsAfterSelf("string").FirstOrDefault()?.Value;
            string? version = fields?.Elements("key").FirstOrDefault(key => key.Value == "CFBundleShortVersionString")?
                .ElementsAfterSelf("string").FirstOrDefault()?.Value;
            return identity == "org.sologub.soloterm" && StableReleaseFeed.TryReadVersion(version, out var parsed) ? parsed : null;
        }
    }

    internal static MacUpdates? TryCreate()
    {
        string contents = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;
        string marker = Path.Combine(contents, ".soloterm-line");
        if (!File.Exists(marker) || !File.Exists(Path.Combine(contents, "Resources", "update", "swap-app"))) { return null; }
        string key = Path.Combine(contents, "Resources", "release-public.pem");
        if (!File.Exists(key) || File.ReadAllText(key).Trim() != ReleaseUpdate.ReadPublicKey().Trim()) { return null; }
        string runtime = File.ReadAllText(marker).Trim() switch
        {
            "self-contained" => "native-aot",
            "framework-dependent" => "framework-dependent",
            _ => string.Empty,
        };
        string? architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        if (runtime.Length == 0 || architecture is null) { return null; }
        var installation = new MacUpdates(new("macos", architecture, runtime));
        return installation.InstalledVersion is null ? null : installation;
    }

    public async Task VerifyAsync(string path, Version version, CancellationToken token)
    {
        var temporary = Directory.CreateTempSubdirectory("soloterm-package-");
        try
        {
            string package = Path.Combine(temporary.FullName, "SoloTerm.pkg");
            await Task.Run(() => ReleaseUpdate.VerifyMacPackage(path, version, target, package), token).ConfigureAwait(false);
            var start = new ProcessStartInfo("/usr/sbin/pkgutil")
            {
                WorkingDirectory = "/",
                UseShellExecute = false,
                RedirectStandardError = true,
            };
            foreach (string argument in new[] { "--expand", package, Path.Combine(temporary.FullName, "expanded") })
            {
                start.ArgumentList.Add(argument);
            }
            using var process = Process.Start(start) ?? throw new IOException("Could not inspect the signed installer.");
            try
            {
                string error = await process.StandardError.ReadToEndAsync(token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                if (process.ExitCode != 0) { throw new InvalidDataException(error); }
            }
            catch (OperationCanceledException) { process.Kill(); throw; }
            var information = XDocument.Load(Path.Combine(temporary.FullName, "expanded", "PackageInfo")).Root;
            if ((string?)information?.Attribute("identifier") != "org.sologub.soloterm" ||
                (string?)information?.Attribute("version") != version.ToString(3))
            {
                throw new InvalidDataException("The signed installer product or version does not match the release listing.");
            }
        }
        finally { Directory.Delete(temporary.FullName, recursive: true); }
    }

    public async Task HandOffAsync(string path, Version version)
    {
        string package = Path.Combine(Path.GetDirectoryName(path)!, $"installer-{Guid.NewGuid():N}.pkg");
        try
        {
            await Task.Run(() => ReleaseUpdate.VerifyMacPackage(path, version, target, package)).ConfigureAwait(false);
            await UnixUpdateCoordinator.StartAsync(package, version, target, _application, string.Empty).ConfigureAwait(false);
        }
        catch { File.Delete(package); File.Delete(package + ".sig"); throw; }
    }
}
