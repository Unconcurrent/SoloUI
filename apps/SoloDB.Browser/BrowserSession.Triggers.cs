using QuickJS.Aot;
using SoloDatabase;
using SoloDatabase.JsonSerializator;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        internal void RemoveTrigger(long id)
        {
            if (!_triggers.Remove(id, out var registration)) return;
            registration.Unregister();
            registration.Root.Dispose();
        }

        private JsValue? RegisterEvent(JsCall call)
        {
            var name = call.Engine.ToString(call.Arg(0));
            var eventName = call.Engine.ToString(call.Arg(1));
            var function = call.Arg(2);
            var contextId = call.Engine.ToInt64(call.Arg(3));
            var root = call.Engine.Root(function);
            try { return call.Engine.From(RegisterEventCore(name, eventName, root, contextId, _engine.ToBoolean(call.Arg(4)))); }
            catch { root.Dispose(); throw; }
        }

        private long RegisterEventCore(string name, string eventName, JsRoot root, long contextId, bool raw)
        {
            var collection = Collection(contextId, name);
            var id = checked(++_nextTrigger);
            string source;
            using (var scope = _engine.OpenScope())
            {
                var stringify = _engine.Eval("Function.prototype.toString");
                source = _engine.ToString(_engine.Call(stringify, root.Value, ReadOnlySpan<JsValue>.Empty));
            }
            Action unregister;
            switch (eventName)
            {
                case "OnInserting":
                    {
                        InsertingHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, null);
                        collection.OnInserting(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                case "OnInserted":
                    {
                        InsertedHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, null);
                        collection.OnInserted(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                case "OnUpdating":
                    {
                        UpdatingHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, context.OldItem);
                        collection.OnUpdating(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                case "OnUpdated":
                    {
                        UpdatedHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, context.OldItem);
                        collection.OnUpdated(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                case "OnDeleting":
                    {
                        DeletingHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, null);
                        collection.OnDeleting(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                case "OnDeleted":
                    {
                        DeletedHandler<JsonValue> handler = context => InvokeEvent(
                            id, root, raw, context, context.CollectionName, context.Item, null);
                        collection.OnDeleted(handler);
                        unregister = () => collection.Unregister(handler);
                        break;
                    }
                default:
                    throw new MissingMethodException($"ISoloDBCollection<JsonValue> does not define '{eventName}'.");
            }
            _triggers.Add(id, new(id, name, eventName, source, root, unregister));
            Print($"Installed {eventName} on {name}. Active until removed or the database closes.");
            return id;
        }

        private JsValue? UnregisterEvent(JsCall call)
        {
            var name = call.Engine.ToString(call.Arg(0));
            var function = call.Arg(1);
            var registrations = _triggers.Values
                .Where(registration => registration.Collection == name && registration.Root.Value.Equals(function))
                .Select(registration => registration.Id)
                .ToArray();
            foreach (var id in registrations) RemoveTrigger(id);
            return call.Engine.Undefined;
        }

        private SoloDBEventsResult InvokeEvent(long triggerId, JsRoot callback, bool raw, ISoloDB actualContext, string collection,
            JsonValue item, JsonValue? oldItem)
        {
            using var scope = _engine.OpenScope();
            var contextId = AddContext(actualContext);
            JsValue result;
            try
            {
                var scriptContext = _engine.Eval($"__databaseProxy({contextId})");
                _engine.SetProperty(scriptContext, "CollectionName", _engine.From(collection));
                _engine.SetProperty(scriptContext, "Item",
                    _engine.Eval("__parse(" + JsonOutput.Quote(ScriptDocument(collection, item, raw)) +
                        $",{(raw ? "null" : JsonOutput.Quote(collection))},{contextId})"));
                if (oldItem is { } previousItem)
                    _engine.SetProperty(scriptContext, "OldItem",
                        _engine.Eval("__parse(" + JsonOutput.Quote(ScriptDocument(collection, previousItem, raw)) +
                        $",{(raw ? "null" : JsonOutput.Quote(collection))},{contextId})"));
                result = _engine.Call(callback.Value, null, scriptContext);
            }
            finally { _contexts.Remove(contextId); }
            if (_engine.ToString(result) == "RemoveHandler")
            {
                if (_triggers.Remove(triggerId, out var registration))
                {
                    registration.Root.Dispose();
                }
                Print($"{collection} handler removed itself.");
                return SoloDBEventsResult.RemoveHandler;
            }
            Print($"{collection} event handler ran inside the mutation transaction.");
            return SoloDBEventsResult.EventHandled;
        }

        private void ClearTriggers()
        {
            foreach (var id in _triggers.Keys.ToArray()) RemoveTrigger(id);
        }

    }
}
