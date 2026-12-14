using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoloUI.Input;

namespace SoloUI.Inspection;

public sealed partial class InspectorSession
{
    private readonly string _protocolSession = Guid.NewGuid().ToString("N");
    private static readonly string[] _logicalKeys = Enum.GetNames<Key>()[1..];
    /// <summary>Executes the documented structured inspector protocol on the UI thread.</summary>
    /// <param name="request">One JSON request. It never evaluates source code.</param>
    /// <returns>One JSON result with an explicit operation path and typed failure code.</returns>
    public async ValueTask<string> ExecuteAsync(string request)
    {
        Verify();
        InspectorReply reply;
        try
        {
            using var document = JsonDocument.Parse(request);
            reply = await ExecuteCoreAsync(document.RootElement);
        }
        catch (InspectorException error) { reply = new() { Error = error.Code, Message = error.Message }; }
        catch (JsonException error) { reply = new() { Error = "InvalidRequest", Message = error.Message }; }
        catch (ArgumentException error) { reply = new() { Error = "InvalidValue", Message = error.Message }; }
        catch (FormatException error) { reply = new() { Error = "InvalidValue", Message = error.Message }; }
        catch (OverflowException error) { reply = new() { Error = "InvalidValue", Message = error.Message }; }
        catch (KeyNotFoundException error) { reply = new() { Error = "InvalidRequest", Message = error.Message }; }
        catch (InvalidOperationException error) { reply = new() { Error = "InvalidRequest", Message = error.Message }; }
        return JsonSerializer.Serialize(reply with { Session = _protocolSession }, InspectorJson.Default.InspectorReply);
    }

    private async ValueTask<InspectorReply> ExecuteCoreAsync(JsonElement request)
    {
        ValidateProtocolSession(request);
        string operation = Required(request, "operation");
        if (operation == "tree") { return new() { Ok = true, Nodes = Tree() }; }
        if (operation == "attach")
        { return new() { Ok = true, Message = "SoloUI inspector protocol 1", Path = "inspection", Keys = _logicalKeys }; }
        if (operation == "restore")
        {
            int id = request.GetProperty("edit").GetInt32();
            if (!_edits.TryGetValue(id, out var edit)) { throw Failure("StaleEdit", "No pending edit has that reference."); }
            return Success(Read(edit.Restore()), "direct-edit");
        }
        var target = request.TryGetProperty("target", out var reference)
            ? Read(Resolve(reference.GetInt32())) : Read(Find(Required(request, "name")));
        switch (operation)
        {
            case "find": case "inspect": return Success(Read(Inspect(target)));
            case "reveal": return Success(Read(Inspect(Read(Reveal(target, request.GetProperty("key").GetInt64())))), "direct-scroll");
            case "focus": return Success(Read(Focus(target)), "semantic-action");
            case "select": return Success(Read(Select(target)), "semantic-action");
            case "input": return InputRequest(target, request);
            case "properties": return new() { Ok = true, State = Read(Inspect(target)), Properties = Properties(target) };
            case "edit":
                var edited = Read(EditRequest(target, Required(request, "property"), request.GetProperty("value")));
                return new()
                {
                    Ok = true,
                    Path = "direct-edit",
                    Edit = edited.Id,
                    Property = edited.Property,
                    Before = edited.Before,
                    After = edited.After,
                    State = State(Target(target.Control)),
                };
            case "capture":
                InspectorBounds? crop = request.TryGetProperty("region", out var region)
                    ? new(Number(region, "x"), Number(region, "y"), Number(region, "width"), Number(region, "height")) : null;
                var captured = Read(Capture(target, crop, request.TryGetProperty("changedOnly", out var changed) && changed.GetBoolean()));
                return new()
                {
                    Ok = true,
                    Path = "presented-raster",
                    State = Read(Inspect(target)),
                    Png = Convert.ToBase64String(captured.Png),
                    CaptureBounds = captured.Bounds,
                };
            case "wait":
                return await WaitRequestAsync(target, request);
            default: throw Failure("Unavailable", $"Unknown inspector operation {operation}.");
        }
    }

    private void ValidateProtocolSession(JsonElement request)
    {
        if ((request.TryGetProperty("target", out _) || request.TryGetProperty("edit", out _)) &&
            (!request.TryGetProperty("session", out var session) || session.GetString() != _protocolSession))
        { throw Failure("StaleSession", "Use the session identity returned with this target or edit reference."); }
    }

    private async ValueTask<InspectorReply> WaitRequestAsync(InspectorTarget target, JsonElement request)
    {
        double milliseconds = request.TryGetProperty("timeoutMs", out var duration) ? duration.GetDouble() : 1000;
        if (!double.IsFinite(milliseconds) || milliseconds <= 0 || milliseconds > 60_000)
        { throw Failure("InvalidValue", "timeoutMs must be positive and at most 60000."); }
        ulong? after = request.TryGetProperty("afterFrame", out var frame) ? frame.GetUInt64() : null;
        string condition = request.TryGetProperty("condition", out var expected) ? expected.GetString() ?? "" : "";
        if (!after.HasValue && condition is not ("focused" or "visible" or "enabled" or "selected"))
        { throw Failure("InvalidRequest", "Wait requires afterFrame or a supported state condition."); }
        var result = await WaitAsync(target, state => (!after.HasValue || state.PresentedFrame > after) && condition switch
        {
            "" => true,
            "focused" => state.Focused,
            "visible" => state.Visible,
            "enabled" => state.Enabled,
            "selected" => state.Selected || state.SelectedCount > 0,
            _ => false,
        }, TimeSpan.FromMilliseconds(milliseconds));
        if (!result.IsSuccess)
        {
            var last = Inspect(target);
            return new() { Error = result.Error.Code, Message = result.Error.Message, State = last.IsSuccess ? last.Value : null };
        }
        return Success(result.Value, "condition-wait");
    }

    private InspectorReply InputRequest(InspectorTarget target, JsonElement request)
    {
        string input = Required(request, "input");
        var state = Read(Inspect(target));
        var bounds = state.Bounds;
        var point = new PointF(request.TryGetProperty("x", out var x) ? Scalar(x) : bounds.X + bounds.Width / 2,
            request.TryGetProperty("y", out var y) ? Scalar(y) : bounds.Y + bounds.Height / 2);
        var modifiers = request.TryGetProperty("modifiers", out var flags) ? (KeyModifiers)flags.GetInt32() : KeyModifiers.None;
        ValidateModifiers(modifiers);
        int before = request.TryGetProperty("deleteBefore", out var deletionBefore) ? deletionBefore.GetInt32() : 0;
        int after = request.TryGetProperty("deleteAfter", out var deletionAfter) ? deletionAfter.GetInt32() : 0;
        var result = input switch
        {
            "click" => SendPointer(target, "Click", point),
            "pointerDown" => SendPointer(target, "Down", point),
            "pointerMove" => SendPointer(target, "Move", point),
            "pointerUp" => SendPointer(target, "Up", point),
            "scroll" => Scroll(target, point, Number(request, "dx"), Number(request, "dy")),
            "text" => Text(target, Required(request, "text"), deleteBefore: before, deleteAfter: after),
            "composition" => Text(target, Required(request, "text"), Required(request, "composition"), before, after),
            "keyDown" => Key(target, ParseKey(request), true, modifiers),
            "keyUp" => Key(target, ParseKey(request), false, modifiers),
            "touchDown" => Touch(target, "Down", request.GetProperty("contact").GetInt64(), point),
            "touchMove" => Touch(target, "Move", request.GetProperty("contact").GetInt64(), point),
            "touchUp" => Touch(target, "Up", request.GetProperty("contact").GetInt64(), point),
            "touchCancel" => Touch(target, "Cancel", request.GetProperty("contact").GetInt64(), point),
            _ => throw Failure("Unavailable", "Unknown simulated input operation."),
        };
        return result.IsSuccess ? Success(result.Value, "simulated-input") : new InspectorReply
        {
            Error = result.Error.Code,
            Message = result.Error.Message,
            State = state,
            Path = "simulated-input",
        };
    }

    private static Key ParseKey(JsonElement request)
    {
        string name = Required(request, "key");
        return name.Length > 0 && char.IsAsciiLetter(name[0]) && Enum.TryParse<Key>(name, out var key) &&
            Enum.IsDefined(key) && key != Input.Key.None ? key : throw Failure("InvalidValue", "Unknown logical key.");
    }

    private static string Required(JsonElement request, string name) => request.GetProperty(name).GetString()
        ?? throw Failure("InvalidRequest", $"{name} must be a string.");

    private static float Number(JsonElement request, string name) => Scalar(request.GetProperty(name));
    private static float Scalar(JsonElement value)
    {
        float number = value.GetSingle();
        return float.IsFinite(number) ? number : throw Failure("InvalidValue", "A numeric input must be finite.");
    }
    private static InspectorReply Success(InspectorState state, string path = "inspection") =>
        new() { Ok = true, State = state, Path = path };
}

internal sealed record InspectorReply
{
    public string Session { get; init; } = "";
    public bool Ok { get; init; }
    public string Path { get; init; } = "inspection";
    public string? Error { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<InspectorState>? Nodes { get; init; }
    public string[]? Keys { get; init; }
    public InspectorState? State { get; init; }
    public int? Edit { get; init; }
    public string? Property { get; init; }
    public string? Before { get; init; }
    public string? After { get; init; }
    public string? Png { get; init; }
    public InspectorBounds? CaptureBounds { get; init; }
    public IReadOnlyList<InspectorProperty>? Properties { get; init; }
}

internal sealed record InspectorProperty(string Name, string Type, string Value, string Declaration, bool CanEdit);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(InspectorReply))]
internal sealed partial class InspectorJson : JsonSerializerContext;
