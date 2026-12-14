using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private readonly ConcurrentDictionary<uint, CancellationTokenSource> _scheduled = new();
    private static string StoreRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoloTerm", "extension-storage");

    private void BindServices(JsEngine engine, string? packagePath, bool canStart, bool canSchedule = false)
    {
        engine.SetGlobal("__canStartService", canStart);
        engine.SetGlobal("__canScheduleService", canSchedule);
        engine.SetGlobalFunction("__namedService", call =>
            call.Engine.FromValueTask(CallNamedServiceAsync(call.Engine.ToString(call.Arg(0)),
                call.Engine.ToString(call.Arg(1)), OperationCancellation)), 2);
        engine.SetGlobalFunction("__startService", call => call.Engine.FromValueTask(StartServiceAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
        engine.SetGlobalFunction("__stopService", call =>
            call.Engine.FromValueTask(StopServiceAsync(call.Engine.ToString(call.Arg(0)))), 1);
        engine.SetGlobalFunction("__extensionStorage", call => call.Engine.FromValueTask(UseStorageAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)),
            call.Engine.ToString(call.Arg(2)), call.Engine.ToString(call.Arg(3)), OperationCancellation)), 4);
        engine.SetGlobalFunction("__runAfter", call => call.Engine.FromValueTask(RunAfterAsync(
            (uint)call.Engine.ToDouble(call.Arg(0)), (uint)call.Engine.ToDouble(call.Arg(1)))), 2);
        engine.SetGlobalFunction("__cancelAfter", call =>
        {
            if (_scheduled.TryGetValue((uint)call.Engine.ToDouble(call.Arg(0)), out var timer))
            {
                try { timer.Cancel(); }
                catch (ObjectDisposedException) { }
            }
            return call.Engine.Undefined;
        }, 1);
        engine.Eval(ReadResource("service-api.js"), "soloterm-service-api.js");

        ValueTask<string> StartServiceAsync(string name, string suppliedPath) => OnScriptUiAsync(() =>
            TerminalExtensions.For(_application!).StartNamedServiceAsync(name, suppliedPath.Length == 0 ? packagePath ?? "" : suppliedPath),
            OperationCancellation);
        ValueTask<string> StopServiceAsync(string name) => OnScriptUiAsync(() =>
            TerminalExtensions.For(_application!).StopNamedServiceAsync(name), OperationCancellation);
    }

    private async ValueTask<string> CallNamedServiceAsync(string instance, string json, CancellationToken cancellation)
    {
        var request = JsonSerializer.Deserialize(json, ScriptJson.Default.NamedServiceCall);
        if (request is null) return ScriptFailure("invalid", "Supply a service action.");
        Guid id = default;
        if (instance.Length != 0 && !Guid.TryParse(instance, out id))
            return ScriptFailure("invalid", "Supply the exact SoloTerm host instance ID.");
        if (instance.Length == 0 || _application is not null && TerminalExtensions.For(_application).ScriptInstance == id)
            return await OnScriptUiAsync(() => TerminalExtensions.For(_application!).InvokeNamedServiceAsync(request),
                cancellation).ConfigureAwait(false);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var reply = await ExtensionHost.SendAsync(id, new("", "<service>", Environment.CurrentDirectory, [], Service: request),
            1000, deadline.Token).ConfigureAwait(false);
        if (!reply.Admitted) return ScriptFailure("unavailable", "The selected SoloTerm host is unavailable.");
        return reply.ScriptResult ?? ScriptFailure("unconfirmed", reply.Error ?? "The selected host did not confirm the service result.");
    }

    private async ValueTask<bool> RunAfterAsync(uint id, uint milliseconds)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        if (!_scheduled.TryAdd(id, timer)) throw new InvalidOperationException("The timer is already registered.");
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), timer.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (timer.IsCancellationRequested) { return false; }
        finally { _scheduled.TryRemove(id, out _); }
    }

    private static async ValueTask<string> UseStorageAsync(string action, string scope, string key, string value,
        CancellationToken cancellation)
    {
        var encodedScope = EncodeStoreName(scope);
        var encodedKey = EncodeStoreName(key);
        if (encodedScope is null || (action != "keys" && encodedKey is null))
            return ScriptFailure("invalid", "A storage namespace and key each need 1 to 100 UTF-8 bytes.");
        string folder = Path.Combine(StoreRoot, encodedScope);
        string path = Path.Combine(folder, encodedKey + ".json");
        try
        {
            cancellation.ThrowIfCancellationRequested();
            switch (action)
            {
                case "keys":
                    var keys = Directory.Exists(folder)
                        ? Directory.EnumerateFiles(folder, "*.json").Select(path => DecodeStoreName(Path.GetFileNameWithoutExtension(path)))
                            .OfType<string>().Order(StringComparer.Ordinal).ToArray()
                        : [];
                    return "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(keys, ScriptJson.Default.StringArray) + "}";
                case "get":
                    try
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                            FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
                        using var reader = new StreamReader(stream);
                        string data = await reader.ReadToEndAsync(cancellation).ConfigureAwait(false);
                        using var parsed = JsonDocument.Parse(data);
                        return "{\"ok\":true,\"value\":{\"found\":true,\"data\":" + parsed.RootElement.GetRawText() + "}}";
                    }
                    catch (IOException failure) when (failure is FileNotFoundException or DirectoryNotFoundException)
                    {
                        return "{\"ok\":true,\"value\":{\"found\":false}}";
                    }
                case "set":
                    using (JsonDocument.Parse(value)) { }
                    Directory.CreateDirectory(folder);
                    string staging = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        await File.WriteAllTextAsync(staging, value, cancellation).ConfigureAwait(false);
                        cancellation.ThrowIfCancellationRequested();
                        File.Move(staging, path, overwrite: true);
                    }
                    finally { File.Delete(staging); }
                    return "{\"ok\":true}";
                case "delete":
                    if (Directory.Exists(folder)) File.Delete(path);
                    return "{\"ok\":true}";
                default: return ScriptFailure("invalid", "Unknown storage operation.");
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            return ScriptFailure("storage-failed", failure.Message);
        }
    }

    private static string? EncodeStoreName(string value) =>
        Encoding.UTF8.GetByteCount(value) is > 0 and <= 100 ? Convert.ToHexString(Encoding.UTF8.GetBytes(value)) : null;

    private static string? DecodeStoreName(string value)
    {
        try { return Encoding.UTF8.GetString(Convert.FromHexString(value)); }
        catch (FormatException) { return null; }
    }
}
