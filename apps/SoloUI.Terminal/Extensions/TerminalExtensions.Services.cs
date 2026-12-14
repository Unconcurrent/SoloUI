using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class TerminalExtensions
{
    private readonly Dictionary<string, NamedService> _namedServices = new(StringComparer.Ordinal);
    internal Guid? ScriptInstance { get; set; }
    private bool HasNamedServices => _namedServices.Values.Any(service => service.Runtime.IsLive || service.Stopping);

    private sealed class NamedService(string path, ExtensionRuntime runtime)
    {
        internal string Path { get; } = path;
        internal ExtensionRuntime Runtime { get; } = runtime;
        internal bool Ready { get; set; }
        internal bool Stopping { get; set; }
    }

    internal async ValueTask<string> StartNamedServiceAsync(string name, string path)
    {
        if (_disposed) return ExtensionRuntime.ScriptFailure("retired", "This SoloTerm host is closing.");
        if (string.IsNullOrWhiteSpace(name) || !Path.IsPathFullyQualified(path))
            return ExtensionRuntime.ScriptFailure("invalid", "Supply a service name and an absolute package path.");

        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (_namedServices.TryGetValue(name, out var running))
        {
            if (!string.Equals(running.Path, path, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return ExtensionRuntime.ScriptFailure("conflict", $"Service '{name}' belongs to another package.");
            if (running.Stopping || !running.Ready)
                return ExtensionRuntime.ScriptFailure("busy", $"Service '{name}' is starting or stopping.");
            if (running.Runtime.IsLive) return "{\"ok\":true}";
            await StopNamedServiceAsync(name);
            if (_disposed) return ExtensionRuntime.ScriptFailure("retired", "This SoloTerm host is closing.");
        }

        var service = new NamedService(path, new ExtensionRuntime(application, path, service: true));
        _namedServices.Add(name, service);
        try
        {
            await service.Runtime.CallAsync("__extensionActivate").WaitAsync(TimeSpan.FromSeconds(18));
            if (service.Stopping || _disposed)
                return ExtensionRuntime.ScriptFailure("retired", $"Service '{name}' closed during activation.");
            service.Ready = true;
            return "{\"ok\":true}";
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException or TimeoutException)
        {
            if (_namedServices.TryGetValue(name, out var current) && ReferenceEquals(current, service))
                await StopNamedServiceAsync(name);
            return ExtensionRuntime.ScriptFailure("activation-failed", ExtensionSettings.FormatFailure(failure));
        }
    }

    internal async ValueTask<string> StopNamedServiceAsync(string name)
    {
        if (!_namedServices.TryGetValue(name, out var service))
            return ExtensionRuntime.ScriptFailure("unavailable", $"Service '{name}' is not running on this host.");
        if (service.Stopping)
            return ExtensionRuntime.ScriptFailure("busy", $"Service '{name}' is already stopping.");
        service.Stopping = true;
        await service.Runtime.DisposeAsync();
        _namedServices.Remove(name);
        return "{\"ok\":true}";
    }

    internal async ValueTask<string> InvokeNamedServiceAsync(NamedServiceCall call)
    {
        if (call.Action == "list")
        {
            var names = _namedServices.Where(pair => Available(pair.Value)).Select(pair => pair.Key).Order(StringComparer.Ordinal);
            return "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(names.ToArray(), ScriptJson.Default.StringArray) + "}";
        }
        if (call.Action != "invoke" || string.IsNullOrWhiteSpace(call.Name) || string.IsNullOrWhiteSpace(call.Command) ||
            call.Argument.ValueKind == JsonValueKind.Undefined)
            return ExtensionRuntime.ScriptFailure("invalid", "Supply a service, command and JSON argument.");
        if (!_namedServices.TryGetValue(call.Name, out var service) || !Available(service))
            return ExtensionRuntime.ScriptFailure("unavailable", $"Service '{call.Name}' is not running on this host.");

        try
        {
            return await InvokeAsync().WaitAsync(TimeSpan.FromSeconds(18));
        }
        catch (TimeoutException)
        {
            return ExtensionRuntime.ScriptFailure("unconfirmed", "The service did not confirm the result. The command may have run.");
        }

        async Task<string> InvokeAsync()
        {
            try { return await service.Runtime.CallAsync("__serviceInvoke", call.Command, call.Argument.GetRawText()); }
            catch (OperationCanceledException)
            {
                return ExtensionRuntime.ScriptFailure("unconfirmed", "The service stopped before confirming the result.");
            }
            catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure))
            {
                return ExtensionRuntime.ScriptFailure("command-failed", ExtensionSettings.FormatFailure(failure));
            }
        }
    }

    private static bool Available(NamedService service) => service.Ready && !service.Stopping && service.Runtime.IsLive;

    private async ValueTask RetirePackageServicesAsync(string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var names = _namedServices.Where(pair => string.Equals(pair.Value.Path, path, comparison)).Select(pair => pair.Key).ToArray();
        foreach (string name in names) await StopNamedServiceAsync(name);
    }

    private async ValueTask RetireNamedServicesAsync()
    {
        var runtimes = _namedServices.Values.Select(value => value.Runtime).ToArray();
        _namedServices.Clear();
        foreach (var runtime in runtimes) await runtime.DisposeAsync();
    }
}

internal sealed record NamedServiceCall(string Action, string? Name, string? Command, JsonElement Argument);
