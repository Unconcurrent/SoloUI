using System.Text.Json;
using System.Text.Json.Nodes;
using SoloDatabase;
using SoloDatabase.Data.Sqlite;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;
using DocumentValue = SoloDatabase.JsonSerializator.JsonValue;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private string ScriptRow(string name, long id, string json, bool raw)
        {
            var model = ModelFor(name);
            var value = ConvertValue(JsonNode.Parse(json), raw ? Model.Unknown : model, Direction.Script);
            if (value is JsonObject obj)
            {
                obj["$__row"] = new JsonArray(name, id.ToString(Invariant), obj.ContainsKey("Id"));
                if (!obj.ContainsKey("Id") && !model.StoredId) obj.Add("Id", BigInt(id.ToString(Invariant)));
            }
            return value?.ToJsonString() ?? "null";
        }

        private long? KeyRow(SqliteConnection db, string name, JsonNode? key)
        {
            if (key == null) throw new ArgumentException("A stored document key is required.");
            using var command = db.CreateCommand();
            // SQLite promotes integers above Int64.MaxValue to REAL on extraction.
            // Compare their stored token to avoid merging adjacent UInt64 keys.
            var condition = key.GetValueKind() == JsonValueKind.Number && ulong.TryParse(key.ToString(), out var n) && n > long.MaxValue
                ? "(Value -> @path)=@key" : "jsonb_extract(Value,@path)=jsonb_extract(@key,'$')";
            command.CommandText = $"SELECT Id FROM {QuoteSqlIdentifier(name)} WHERE {condition} LIMIT 2";
            command.Parameters.AddWithValue("@path", PathOf(ModelFor(name).KeyName ??
                throw new ArgumentException($"Use a physical bigint Id for {name}.")));
            command.Parameters.AddWithValue("@key", key.ToJsonString());
            using var rows = command.ExecuteReader();
            if (!rows.Read()) return null;
            var id = rows.GetInt64(0);
            if (rows.Read()) throw new InvalidOperationException("The document key is ambiguous.");
            return id;
        }

        private JsonNode? StoredKey(SqliteConnection db, string name, string input, Direction direction)
        {
            var model = ModelFor(name);
            var type = model.Field(model.KeyName ?? throw new ArgumentException($"Use a physical bigint Id for {name}."));
            var value = direction == Direction.Editor ? type.ParseEdit(input, false) : JsonNode.Parse(input);
            return ConvertValue(value, type, direction, db);
        }

        private long? FindRow(SqliteConnection db, string name, JsonElement key)
        {
            var model = ModelFor(name);
            if (key.ValueKind == JsonValueKind.Object)
            {
                bool physical = key.TryGetProperty("RowId", out var row);
                bool custom = key.TryGetProperty("TypedId", out var typed);
                if (physical && custom) throw new ArgumentException("Specify either RowId or TypedId.");
                if (physical) return ReadInt64(row);
                if (custom) return KeyRow(db, name, StoredKey(db, name, typed.GetRawText(), Direction.Store));
                if (model.KeyName is { } field && model.Field(field).Value.Wide)
                    throw new ArgumentException($"For {name}, use {{ RowId: id }} or {{ TypedId: key }}. Both IDs are bigint.");
                return ReadInt64(key);
            }
            return model.CustomId ? KeyRow(db, name, StoredKey(db, name, key.GetRawText(), Direction.Store)) : ReadInt64(key);
        }

        private int DeleteByKey(ISoloDB tx, string name, JsonElement key)
        {
            var collection = tx.GetUntypedCollection(name);
            using var db = collection.GetInternalConnection();
            var id = FindRow(db, collection.Name, key);
            return id.HasValue ? DeleteRow(tx, name, id.Value) : 0;
        }

        private string Lookup(ISoloDBCollection<DocumentValue> collection, JsonElement key, bool raw, bool required)
        {
            using var db = collection.GetInternalConnection();
            var name = collection.Name;
            long? id = FindRow(db, name, key);
            if (id.HasValue)
            {
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT json(Value) FROM {QuoteSqlIdentifier(name)} WHERE Id=@id";
                command.Parameters.AddWithValue("@id", id.Value);
                if (command.ExecuteScalar() is string json) return ScriptRow(name, id.Value, json, raw);
            }
            if (required) throw new KeyNotFoundException($"No matching {name} document.");
            return "null";
        }

        private void Replace(long receiver, ISoloDBCollection<DocumentValue> collection, JsonElement argument, bool raw,
            long? physical, bool? hasStoredId)
        {
            var value = Store(collection, argument, raw, physical);
            var name = collection.Name;
            var model = ModelFor(name);
            if (!physical.HasValue && !model.CustomId && !model.PhysicalId)
                throw new ArgumentException($"Missing physical row identity for {name}. " +
                    "Update a retrieved document or use ReplaceOne with an explicit predicate.");
            var obj = value as JsonObject;
            var key = obj?[model.KeyName ?? "Id"];
            if (!model.StoredId && !(hasStoredId ?? model.Raw)) obj?.Remove("Id");
            WriteCollection(receiver, tx =>
            {
                using var db = tx.GetUntypedCollection(name).GetInternalConnection();
                long? id = physical ?? (model.CustomId ? KeyRow(db, name, key) : model.StoredId ? null : key?.GetValue<long>());
                if (!id.HasValue) throw new KeyNotFoundException($"No matching {name} document Id.");
                if (model.CustomId && key == null) throw new ArgumentException("Supply the document key for the replacement.");
                int count = db.Execute($"UPDATE {QuoteSqlIdentifier(name)} SET Value=jsonb(@value) WHERE Id=@id",
                    new { value = value?.ToJsonString() ?? "null", id = id.Value });
                if (count != 1) throw new KeyNotFoundException($"No {name} row {id}.");
                WriteLinks(db, name, id.Value, argument, ReadRelations(db, name), raw);
                return count;
            });
        }
    }
}
