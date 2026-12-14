using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private static readonly ConditionalWeakTable<Control, ObjectData> _objectData = new();

    private void BindObjectData(JsEngine engine) => engine.SetGlobalFunction("__extensionObjectData", call =>
        call.Engine.FromValueTask(UseDataAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)),
            call.Engine.ToString(call.Arg(2)))), 3);

    private ValueTask<string> UseDataAsync(string kind, string identity, string wire) => OnScriptUiAsync(() =>
    {
        var target = FindDataOwner(kind, identity);
        if (target is null || target.IsDisposingOrDisposed) return new(ScriptFailure("retired", "This object has retired."));
        try
        {
            using var document = JsonDocument.Parse(wire);
            return new(_objectData.GetOrCreateValue(target).Operate(document.RootElement));
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(ScriptFailure("invalid", "Supply an object data operation with valid JSON values."));
        }
    }, OperationCancellation);

    private Control? FindDataOwner(string kind, string identity)
    {
        if (kind == "control")
        {
            int separator = identity.LastIndexOf('/');
            return separator > 0 &&
                int.TryParse(identity.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                && _controlViews.TryGetValue(identity[..separator], out var view) ? view.FindControl(id) : null;
        }
        if (!Guid.TryParse(identity, out var key)) return null;
        return kind switch
        {
            "window" => Windows().FirstOrDefault(window => window.ScriptWindowId == key),
            "tab" => Windows().Select(window => window.FindScriptTab(key)).FirstOrDefault(page => page is not null),
            "pane" => FindObservedPane(identity),
            _ => null,
        };
    }

    private sealed class ObjectData
    {
        private Dictionary<string, JsonElement> _fields = new(StringComparer.Ordinal);
        private ulong _revision;

        internal string Operate(JsonElement request)
        {
            switch (request.GetProperty("action").GetString())
            {
                case "read": return Snapshot();
                case "replace":
                    if (request.GetProperty("revision").GetString() != _revision.ToString(CultureInfo.InvariantCulture))
                        return ScriptFailure("conflict", "The object data changed. Read it again before updating.");
                    var next = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var field in request.GetProperty("values").EnumerateObject()) next[field.Name] = field.Value.Clone();
                    _fields = next;
                    _revision++;
                    return "{\"ok\":true}";
            }

            string name = request.GetProperty("key").GetString() ?? throw new InvalidOperationException();
            switch (request.GetProperty("action").GetString())
            {
                case "get":
                    return _fields.TryGetValue(name, out var data)
                        ? "{\"ok\":true,\"value\":{\"found\":true,\"data\":" + data.GetRawText() + "}}"
                        : "{\"ok\":true,\"value\":{\"found\":false}}";
                case "set":
                    _fields[name] = request.GetProperty("value").Clone();
                    _revision++;
                    return "{\"ok\":true}";
                case "delete":
                    if (_fields.Remove(name)) _revision++;
                    return "{\"ok\":true}";
                default: return ScriptFailure("invalid", "Unknown object data operation.");
            }
        }

        private string Snapshot()
        {
            var buffer = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writer.WriteBoolean("ok", true);
            writer.WriteStartObject("value");
            writer.WriteString("revision", _revision.ToString(CultureInfo.InvariantCulture));
            writer.WriteStartObject("values");
            foreach (var (name, value) in _fields)
            {
                writer.WritePropertyName(name);
                value.WriteTo(writer);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.Flush();
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
    }
}
