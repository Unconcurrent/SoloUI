using System.Text.Json;

namespace QuickJS.Aot.Binding;

public sealed record JsViewProperty(string Name, Action<Utf8JsonWriter, object> Read, Action<object, JsonElement>? Write);

public sealed record JsViewEvent(string Name, IReadOnlyList<string> Properties, Func<object, Action<object>, Action> Subscribe,
    Action<Utf8JsonWriter, object>? ReadArguments);

public sealed record JsViewAction(string Name, Func<object, JsonElement, ValueTask<string>> Invoke);

public sealed record JsViewSlot(Func<object, object?> Read, Action<object, object?> Write, Predicate<object> Accepts);

public sealed record JsViewType(string Module, string Name, string Declaration, IReadOnlyList<string> Aliases, JsBindingType Binding,
    Func<object> Create, IReadOnlyList<JsViewProperty> Properties, IReadOnlyList<JsViewEvent> Events, IReadOnlyList<JsViewAction> Actions,
    Func<object, object>? Children, IReadOnlyList<JsViewSlot> Slots);
