using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed class ExtensionHost : IDisposable
{
    private readonly TerminalLaunchEndpoint _endpoint;
    private readonly string _marker;
    internal bool IsServing => _endpoint.IsServing;

    private ExtensionHost(TerminalLaunchEndpoint endpoint, string marker)
    {
        _endpoint = endpoint;
        _marker = marker;
    }

    private static string RegistryDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "SoloTerm", TerminalLaunchEndpoint.ScriptDesktopScope());

    internal static ExtensionHost? Start(Application application)
    {
        if (!ExtensionRuntime.IsSupported) return null;
        Guid id = Guid.NewGuid();
        var endpoint = TerminalLaunchEndpoint.CreateScriptHost(id);

        try
        {
            if (endpoint.TryListen((request, _, stop) => request is { Arguments: [ExtensionScriptCli.WireArgument], Script: { } script }
                ? TerminalExtensions.ReceiveScriptAsync(application, script, stop, id) : Task.FromResult(TerminalLaunchReply.Refused),
                application.Wake)
                != LaunchListenerState.Listening)
            {
                endpoint.Dispose();
                return null;
            }
            var directory = Directory.CreateDirectory(RegistryDirectory);
            string marker = Path.Combine(directory.FullName, id.ToString("N"));
            using (new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
            TerminalExtensions.For(application).ScriptInstance = id;
            return new ExtensionHost(endpoint, marker);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            endpoint.Dispose();
            return null;
        }
    }

    internal static async Task<ScriptHostState[]> ListAsync(string directory, CancellationToken cancellation)
    {
        var registry = RegistryDirectory;
        if (!Directory.Exists(registry)) return [];
        var candidates = new List<Task<ScriptHostState?>>();
        foreach (var marker in Directory.EnumerateFiles(registry))
        {
            if (Guid.TryParseExact(Path.GetFileName(marker), "N", out var id))
                candidates.Add(InspectAsync(id, directory, cancellation));
        }
        var states = await Task.WhenAll(candidates).ConfigureAwait(false);
        return states.OfType<ScriptHostState>().OrderByDescending(state => state.Windows.Any(window => window.Active))
            .ThenByDescending(state => state.ActivatedAt).ThenBy(state => state.Id).ToArray();
    }

    private static async Task<ScriptHostState?> InspectAsync(Guid id, string directory, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        var reply = await SendAsync(id, new("", "<inventory>", directory, [], Inventory: true), 500, deadline.Token)
            .ConfigureAwait(false);
        if (reply is not { Admitted: true, Error: null, ScriptResult: { } json }) return null;
        var state = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptHostState);
        return state?.Id == id ? state : null;
    }

    internal static async Task<TerminalLaunchReply> SendAsync(Guid id, ExtensionScriptRequest script,
        int connectMilliseconds, CancellationToken cancellation)
    {
        using var endpoint = TerminalLaunchEndpoint.CreateScriptHost(id);
        return await endpoint.ForwardScript(new([ExtensionScriptCli.WireArgument], script.Directory, null, null,
            Script: script with { Instance = id }), connectMilliseconds, cancellation).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { File.Delete(_marker); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { _endpoint.Dispose(); }
    }
}
