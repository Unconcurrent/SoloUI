using System.Text.Json;
using System.Text.Json.Nodes;
using QuickJS.Aot;
using SoloDatabase;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;
using DocumentValue = SoloDatabase.JsonSerializator.JsonValue;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private readonly Dictionary<string, ISoloDBCollection<DocumentValue>> _roots = new(StringComparer.Ordinal);

        private ISoloDBCollection<DocumentValue> Collection(long receiver, string name)
        {
            if (receiver != 0) return ResolveDatabase(receiver).GetUntypedCollection(name);
            if (!_roots.TryGetValue(name, out var collection))
                _roots.Add(name, collection = Database.GetUntypedCollection(name));
            return collection;
        }

        // An event is already inside a live SQLite statement. Only our own bookkeeping joins it.
        // Explicit WithTransaction calls always go through the receiver's public API.
        private T WriteCollection<T>(long receiver, Func<ISoloDB, T> operation)
        {
            var database = ResolveDatabase(receiver);
            return IsEvent(database) ? operation(database) : Transaction(receiver != 0,
                callback => database.WithTransaction(callback), operation);
        }

        private static bool IsEvent(ISoloDB database) =>
            database is ISoloDBItemEventContext<DocumentValue> or ISoloDBUpdatingEventContext<DocumentValue>;

        private JsValue? DatabaseCall(JsCall call)
        {
            var contextId = call.Engine.ToInt64(call.Arg(0));
            var db = ResolveDatabase(contextId);
            var method = call.Engine.ToString(call.Arg(1));
            var name = call.Engine.ToString(call.Arg(2));
            switch (method)
            {
                case "CollectionExists": return _engine.From(db.CollectionExists(name));
                case "Optimize": db.Optimize(); return _engine.Undefined;
                case "GetCollection":
                    return _engine.From(Collection(contextId, name).Name);
                case "DropCollection":
                    db.DropCollection(name);
                    break;
                case "DropCollectionIfExists":
                    if (!db.DropCollectionIfExists(name)) return _engine.From(false);
                    break;
                default: throw new MissingMethodException(method);
            }
            _roots.Remove(name);
            _compiled.Remove(name);
            return method == "DropCollection" ? _engine.Undefined : _engine.From(true);
        }

        private string CollectionCall(string name, string method, string json, long contextId, bool raw)
        {
            var collection = Collection(contextId, name);
            using var arguments = JsonDocument.Parse(json);
            var args = arguments.RootElement;
            string Text(int i) => args[i].GetString() ?? throw new ArgumentException("Expected text.");
            switch (method)
            {
                case "InTransaction": return collection.InTransaction ? "true" : "false";
                case "IncludeType": return collection.IncludeType ? "true" : "false";
                case "Insert":
                case "InsertOrReplace":
                case "InsertBatch":
                case "InsertOrReplaceBatch":
                    return Insert(contextId, collection, method, args, raw);
                case "TryGetById":
                case "GetById":
                    return Lookup(collection, args[0], raw, method == "GetById");
                case "Update":
                    Replace(contextId, collection, args[0], raw, args.GetArrayLength() > 1 ? ReadInt64(args[1]) : null,
                        args.GetArrayLength() > 2 ? args[2].GetBoolean() : null);
                    break;
                case "Delete":
                    return WriteCollection(contextId, tx => DeleteByKey(tx, name, args[0])).ToString(Invariant);
                case "Count": return collection.Count().ToString(Invariant);
                default: return IndexCall(collection, method, Text, args.GetArrayLength(), raw);
            }
            return "null";
        }

        private string IndexCall(ISoloDBCollection<DocumentValue> collection, string method,
            Func<int, string> text, int length, bool raw)
        {
            switch (method)
            {
                case "VerifySearchIndex":
                    var check = collection.VerifySearchIndex(text(0));
                    return new JsonObject
                    {
                        ["Name"] = check.Name,
                        ["IsValid"] = check.IsValid,
                        ["Findings"] = new JsonArray(check.Findings.Select(f => new JsonObject
                        {
                            ["Kind"] = f.Kind.ToString(),
                            ["ObjectName"] = f.ObjectName,
                            ["Description"] = f.Description
                        }).ToArray())
                    }.ToJsonString();
                case "ListSearchIndexes": return JsonOutput.SearchIndexes(collection.ListSearchIndexes());
                case "RebuildSearchIndex": collection.RebuildSearchIndex(text(0)); break;
                case "DropSearchIndexIfExists": return collection.DropSearchIndexIfExists(text(0)) ? "true" : "false";
                case "OptimizeSearchIndex": collection.OptimizeSearchIndex(text(0)); break;
                case "EnsureAddedAttributeIndexes": collection.EnsureAddedAttributeIndexes(); break;
                case "EnsureIndex":
                case "EnsureUniqueAndIndex":
                case "DropIndexIfExists":
                    var path = Enumerable.Range(0, length).Select(text).ToArray();
                    var index = FieldIndex.Resolve(raw ? Model.Unknown : ModelFor(collection.Name), path);
                    var action = method switch
                    {
                        "EnsureIndex" => IndexAction.Create,
                        "EnsureUniqueAndIndex" => IndexAction.Unique,
                        _ => IndexAction.Drop
                    };
                    return index.Apply(collection, path, action).ToString(Invariant);
                default: throw new MissingMethodException(method);
            }
            return "null";
        }

        private string Insert(long receiver, ISoloDBCollection<DocumentValue> collection, string method, JsonElement args, bool raw)
        {
            var source = args[0];
            bool replace = method.StartsWith("InsertOrReplace", StringComparison.Ordinal);
            bool batch = method.EndsWith("Batch", StringComparison.Ordinal);
            var model = ModelFor(collection.Name);
            var items = batch ? source.EnumerateArray().Select(Prepare).ToArray() : [Prepare(source, 0)];

            (long Id, string Value) Prepare(JsonElement item, int index)
            {
                var origin = args.GetArrayLength() > 1 ? args[1][index] : default;
                long? physical = origin.ValueKind == JsonValueKind.Array ? ReadInt64(origin[0]) : null;
                var value = Store(collection, item, raw, physical);
                return PrepareRow(model, value, origin, replace);
            }

            var ids = WriteCollection(receiver, transaction =>
            {
                var target = transaction.GetUntypedCollection(collection.Name);
                using var connection = target.GetInternalConnection();
                var verb = replace ? "INSERT OR REPLACE" : "INSERT";
                var table = QuoteSqlIdentifier(collection.Name);
                var sql = $"{verb} INTO {table}(Id,Value) VALUES(NULLIF(@id,0),jsonb(@value)) RETURNING Id";
                var relations = ReadRelations(connection, collection.Name);
                var inserted = new long[items.Length];
                for (int i = 0; i < items.Length; i++)
                {
                    var row = items[i];
                    var id = model.KeyName is { } field && replace && row.Id == 0
                        ? KeyRow(connection, collection.Name, JsonNode.Parse(row.Value)?[field]) ?? row.Id : row.Id;
                    long InsertRow() => connection.QueryFirst<long>(sql, new { id, value = row.Value });
                    inserted[i] = replace && id > 0
                        ? ReplacePreservingLinks(connection, collection.Name, id, InsertRow)
                        : InsertRow();
                    WriteLinks(connection, collection.Name, inserted[i], batch ? source[i] : source, relations, raw);
                }
                return inserted;
            });
            return batch ? JsonOutput.Int64s(ids) : ids[0].ToString(Invariant);
        }

        private static (long Id, string Value) PrepareRow(Model model, JsonNode? value, JsonElement origin, bool replace)
        {
            long id = 0;
            if (model.KeyName is { } field && value?[field] == null) throw new ArgumentException($"Supply {field}.");
            if (!model.StoredId && origin.ValueKind != JsonValueKind.Array && value is JsonObject obj && obj["Id"] is { } key)
            {
                if (replace && !model.PhysicalId && !model.CustomId)
                    throw new ArgumentException("Ambiguous Id. Use a retrieved row or ReplaceOne with an explicit predicate.");
                id = key.GetValue<long>();
                if (id < 0) throw new ArgumentOutOfRangeException(nameof(value), "Id must be zero or positive.");
                obj.Remove("Id");
            }
            if (origin.ValueKind == JsonValueKind.Array)
            {
                id = ReadInt64(origin[0]);
                if (!origin[1].GetBoolean() && !model.StoredId && value is JsonObject row) row.Remove("Id");
            }
            return (id, value?.ToJsonString() ?? "null");
        }
    }
}
