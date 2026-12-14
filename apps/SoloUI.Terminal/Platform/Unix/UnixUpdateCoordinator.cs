using System.Diagnostics;

namespace SoloUI.Terminal.Platform.Unix;

internal static class UnixUpdateCoordinator
{
    internal static bool IsApplying(string cache, bool macOS)
    {
        string path = Path.Combine(cache, "activation");
        if (!File.Exists(path)) { return false; }
        try
        {
            if (macOS)
            {
                if (!int.TryParse(File.ReadAllText(path).Trim(), out int owner)) { return true; }
                using var process = Process.GetProcessById(owner);
                return !process.HasExited;
            }
            using var lease = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (ArgumentException) { return false; }
        catch (IOException) { return true; }
    }

    internal static async Task StartAsync(string package, Version version, ReleaseTarget target, string root, string helper)
    {
        string cache = Path.GetDirectoryName(Path.GetDirectoryName(package))!;
        string script = Path.Combine(cache, $"coordinator-{Guid.NewGuid():N}.sh");
        using var resource = typeof(UnixUpdateCoordinator).Assembly.GetManifestResourceStream("soloterm.update-unix.sh")
            ?? throw new InvalidOperationException("The update coordinator resource is missing.");
        using var reader = new StreamReader(resource);
        await File.WriteAllTextAsync(script, await reader.ReadToEndAsync().ConfigureAwait(false)).ConfigureAwait(false);
        var start = new ProcessStartInfo("/bin/sh")
        {
            WorkingDirectory = "/",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(script);
        start.Environment["SOLOTERM_UPDATE_SOURCE"] = package;
        start.Environment["SOLOTERM_UPDATE_VERSION"] = version.ToString(3);
        start.Environment["SOLOTERM_UPDATE_READY"] = Path.Combine(cache, "ready");
        start.Environment["SOLOTERM_UPDATE_CACHE"] = cache;
        start.Environment["SOLOTERM_UPDATE_PLATFORM"] = target.Platform;
        start.Environment["SOLOTERM_UPDATE_ROOT"] = root;
        start.Environment["SOLOTERM_UPDATE_HELPER"] = helper;
        start.Environment["SOLOTERM_UPDATE_OWNER"] = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string attempt = Path.Combine(cache, "activation-attempt");
        start.Environment["SOLOTERM_UPDATE_PREVIOUS_ATTEMPT"] = File.Exists(attempt)
            ? await File.ReadAllTextAsync(attempt).ConfigureAwait(false) : string.Empty;
        start.Environment["SOLOTERM_UPDATE_ATTEMPT"] = Guid.NewGuid().ToString("N");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var process = Process.Start(start) ?? throw new IOException("Could not start the update coordinator.");
            try
            {
                if (await process.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false) != "ready")
                {
                    throw new IOException("The update coordinator did not accept the staged package.");
                }
            }
            catch { process.Kill(); throw; }
        }
        catch { File.Delete(script); throw; }
    }
}
