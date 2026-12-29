using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using SoloDatabase;
using SoloDatabase.Data.Sqlite;
using DocumentValue = SoloDatabase.JsonSerializator.JsonValue;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private static CultureInfo Invariant => CultureInfo.InvariantCulture;

        // SoloDB 1.4.3 uses NUMERIC_NORMALIZE during numerical migration. Give it a JSON
        // number token, never a quoted string (which would already denote a stored key).
        private static string EncodeExact(SqliteConnection connection, string input, bool integer)
        {
            var number = integer ? BigInteger.Parse(input, NumberStyles.Integer, Invariant).ToString(Invariant)
                : Model.ExactDecimal(input);
            return connection.QueryFirst<string>("SELECT NUMERIC_NORMALIZE(@kind,@number)", new { kind = integer ? 3 : 2, number });
        }

        private enum Direction { Store, Display, Script, Editor }

        private static JsonNode? ConvertValue(JsonNode? node, Model model, Direction direction,
            SqliteConnection? connection = null, JsonNode? original = null)
        {
            if (direction is Direction.Store or Direction.Editor) ValidateShape(node, model);
            if (node == null) return null;
            var shape = model.Value;
            model = model.Resolve(node);
            if (original is JsonValue leaf && Unchanged(leaf, node, model, direction)) return leaf.DeepClone();
            if (node is JsonObject obj)
            {
                if (direction == Direction.Store && obj.Count == 1 &&
                    (obj["$__bigint"] ?? obj["$__number"]) is { } literal)
                {
                    node = JsonNode.Parse(literal.GetValue<string>())!;
                    if (node?.GetValueKind() != JsonValueKind.Number) throw new FormatException("Expected a JSON number.");
                }
                else
                {
                    var result = ConvertObject(obj, model, direction, connection, original as JsonObject);
                    if (direction is Direction.Store or Direction.Editor) shape.NormalizeCase(result);
                    return result;
                }
            }
            if (node is JsonArray array)
            {
                for (int i = 0; i < array.Count; i++)
                {
                    var value = ConvertValue(array[i], model.At(i), direction, connection,
                        original is JsonArray previous && i < previous.Count ? previous[i] : null);
                    if (!ReferenceEquals(value, array[i])) array[i] = value;
                }
                return array;
            }
            return Scalar(node, model, direction, connection);
        }

        // A read can format a value or change its representation. Compare in the caller's
        // representation before applying any lossy or normalizing conversion to a stored leaf.
        private static bool Unchanged(JsonValue original, JsonNode node, Model model, Direction direction)
        {
            if (direction is not (Direction.Store or Direction.Editor)) return false;
            var view = direction == Direction.Store ? Direction.Script : Direction.Display;
            return JsonNode.DeepEquals(node, Scalar(original, model, view, null));
        }

        private static JsonObject ConvertObject(JsonObject obj, Model model, Direction direction, SqliteConnection? connection,
            JsonObject? original)
        {
            List<(string Key, JsonNode? Value)>? renamed = null;
            foreach (var key in obj.Select(pair => pair.Key).ToArray())
            {
                var field = direction == Direction.Store && key.StartsWith("$$", StringComparison.Ordinal) ? key[1..] : key;
                var child = model.Field(field);
                if (direction == Direction.Store && child.Many)
                {
                    obj.Remove(key);
                    continue;
                }
                var value = ConvertValue(obj[key], child, direction, connection, original?[field]);
                if (direction == Direction.Script && key.StartsWith('$') ||
                    direction == Direction.Store && key.StartsWith("$$", StringComparison.Ordinal))
                {
                    obj.Remove(key);
                    (renamed ??= []).Add((direction == Direction.Script ? "$" + key : key[1..], value));
                }
                else if (!ReferenceEquals(value, obj[key])) obj[key] = value;
            }
            if (renamed != null)
                foreach (var (key, value) in renamed) obj.Add(key, value);
            if (direction == Direction.Script) AddDefaults(obj, model);
            return obj;
        }

        private static void AddDefaults(JsonObject obj, Model model)
        {
            JsonObject? missing = null;
            foreach (var (field, type) in model.Fields)
            {
                string key = field.StartsWith('$') ? "$" + field : field;
                if (field == "Id" && !model.StoredId || obj.ContainsKey(key) || type.Raw || type.Many) continue;
                (missing ??= new())[key] = DefaultReadValue(type);
            }
            if (missing != null) obj["$__defaults"] = missing;
        }

        private static JsonNode? Scalar(JsonNode node, Model model, Direction direction, SqliteConnection? connection)
        {
            var text = node.ToString();
            if (model.Encoding is "exact decimal numeric key string" or "exact integer numeric key string")
            {
                bool integer = model.Name == "BigInteger";
                if (direction is Direction.Store or Direction.Editor) return JsonValue.Create(EncodeExact(connection!, text, integer));
                if (node.GetValueKind() != JsonValueKind.String) return node;
                if (integer && StoredNumeric.TryDecodeBigInteger(text, out var count))
                    return direction == Direction.Script ? BigInt(count.ToString(Invariant)) : JsonValue.Create(count.ToString(Invariant));
                if (!integer && StoredNumeric.TryDecodeDecimal(text, out var amount)) return JsonValue.Create(amount.ToString(Invariant));
                if (direction == Direction.Display) return node;
                throw new FormatException($"Invalid stored {model.Name} key. Inspect the raw value in SQL.");
            }
            if (direction == Direction.Display && Temporal.TryFormat(model, text, out var formatted))
                return JsonValue.Create(formatted);
            if (direction is Direction.Store or Direction.Editor)
            {
                if (Temporal.IsTemporal(model))
                {
                    if (node.GetValueKind() == JsonValueKind.String && Temporal.TryParse(model, text, out var stored))
                        return JsonValue.Create(stored);
                    return JsonValue.Create(Temporal.Validate(model, text));
                }
                model.ValidateNumber(text);
                if (model.Name == "Guid") return JsonValue.Create(Guid.Parse(text).ToString("D"));
                if (model.Encoding == "base64 string") Convert.FromBase64String(text);
            }
            if (direction == Direction.Script && node.GetValueKind() == JsonValueKind.Number)
            {
                if (model.Wide) return BigInt(text);
                if (model.Encoding.StartsWith("binary floating point", StringComparison.Ordinal))
                    return new JsonObject { ["$__number"] = text };
                if (BigInteger.TryParse(text, NumberStyles.Integer, Invariant, out var n))
                {
                    if (BigInteger.Abs(n) > 9007199254740991) return BigInt(text);
                }
                else return new JsonObject { ["$__number"] = text };
            }
            return node;
        }

        private static void ValidateShape(JsonNode? node, Model model)
        {
            if (model == Model.Unknown) return;
            if (node == null && model.CanBeNull) return;
            model = model.Value;
            var kind = node?.GetValueKind() ?? JsonValueKind.Null;
            bool valid = model switch
            {
                { Map: true } or { Record: true } => node is JsonObject,
                { Tuple: true } => node is JsonArray tuple && tuple.Count == model.Slots.Length,
                { Element: not null } => node is JsonArray,
                { Primitive: "number" } when node is JsonObject number => number.Count == 1 && number.ContainsKey("$__number"),
                { Wide: true } when node is JsonObject obj => obj.Count == 1 && obj.ContainsKey("$__bigint"),
                { Name: "Decimal" or "BigInteger" } => kind is JsonValueKind.String or JsonValueKind.Number,
                { Primitive: "boolean" } => kind is JsonValueKind.True or JsonValueKind.False,
                { Primitive: "string" } => kind == JsonValueKind.String,
                { Primitive: "number" or "bigint" } => kind == JsonValueKind.Number ||
                    kind == JsonValueKind.String && Temporal.TryParse(model, node!.ToString(), out _),
                _ => true
            };
            if (!valid) throw new FormatException($"Expected {model.Label}, received {kind}.");
        }

        // Script reads expose the CLR scalar defaults without persisting synthetic fields on unrelated updates.
        private static JsonNode? DefaultReadValue(Model type)
        {
            if (type.CanBeNull) return null;
            if (type.Name == "DateTimeOffset")
                return BigInt(DateTimeOffset.MinValue.ToUnixTimeMilliseconds().ToString(Invariant));
            if (type.Wide) return BigInt("0");
            if (type.Name == "Guid") return JsonValue.Create(Guid.Empty.ToString("D"));
            if (type.Name == "Decimal") return JsonValue.Create("0");
            if (type.Primitive == "boolean") return JsonValue.Create(false);
            return JsonValue.Create(0);
        }

        private static JsonObject BigInt(string text) => new() { ["$__bigint"] = text };

        private string ScriptDocument(string name, DocumentValue value, bool raw)
        {
            var model = raw ? Model.Unknown : ModelFor(name);
            var node = ConvertValue(JsonNode.Parse(value.ToJsonString()), model, Direction.Script);
            if (!model.StoredId && node is JsonObject obj && obj["Id"]?.GetValueKind() == JsonValueKind.Number)
                obj["Id"] = BigInt(obj["Id"]!.ToString());
            return node?.ToJsonString() ?? "null";
        }

        private JsonNode? Store(ISoloDBCollection<DocumentValue> collection, JsonElement value, bool raw, long? row)
        {
            using var connection = collection.GetInternalConnection();
            var model = raw ? Model.Unknown : ModelFor(collection.Name);
            JsonNode? original = null;
            if (row.HasValue && !model.Raw)
            {
                using var read = connection.CreateCommand();
                read.CommandText = $"SELECT json(Value) FROM {QuoteSqlIdentifier(collection.Name)} WHERE Id=@row";
                read.Parameters.AddWithValue("@row", row.Value);
                if (read.ExecuteScalar() is string json) original = JsonNode.Parse(json);
            }
            var result = ConvertValue(JsonNode.Parse(value.GetRawText()), model, Direction.Store, connection, original);
            ModelFor(collection.Name).ValidateDictionaries(result);
            return result;
        }
    }
}
