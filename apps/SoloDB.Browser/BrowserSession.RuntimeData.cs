using System.Text.Json;
using System.Text.Json.Nodes;
using SoloDatabase.Data.Sqlite;

namespace SoloDB.Browser;

internal sealed record Browse(string Name, string Filter = "", string Sort = "Id", bool Descending = false, int Offset = 0)
{
    internal const int Limit = 100;
    internal bool Scalar { get; init; }
    internal bool StoredSort { get; init; }
    internal string? SearchIndex { get; init; }
}

internal sealed record Document(long Id, string Original, JsonObject Values, bool Scalar)
{
    internal Dictionary<string, string> Captions { get; } = new(StringComparer.Ordinal);
    internal static string Caption(JsonObject obj, Model type, long id, bool includeRow)
    {
        var name = (obj["Name"] ?? obj["Title"] ?? obj["Label"] ?? obj["Product"] ?? obj["Text"])?.ToString();
        var key = type.KeyName ?? (obj.ContainsKey(nameof(Id)) ? nameof(Id) : null);
        string? identifier = key != null && obj[key] != null ? $"{(key == "Id" ? "Stored Id" : key)} {obj[key]}" : null;
        if (includeRow && type.KeyName == null) identifier = $"Row Id {id}" + (identifier != null ? "   " + identifier : "");
        if (name == null)
            name = obj.FirstOrDefault(pair => pair.Key != key && !pair.Key.StartsWith('$') &&
                pair.Value?.GetValueKind() == JsonValueKind.String).Value?.ToString();
        if (string.IsNullOrEmpty(name)) return identifier ?? "";
        if (string.IsNullOrEmpty(identifier)) return name;
        return includeRow ? $"{identifier}   {name}" : $"{name}   {identifier}";
    }
    internal Model Field(Model contract, string key) => Scalar && key == "Value" ? contract : contract.Field(key);
}
internal sealed record IndexInfo(string Name, string Definition, bool Search, bool Unique, string? SearchFields,
    string? SortKey = null, bool Primary = false)
{
    internal string Kind => Search ? "Full-text search" : Unique ? "Unique index" : "Index";
    internal string Fields => SortKey ?? SearchFields ?? Name;
}
internal sealed record CollectionSnapshot(Browse Query, Model Contract, Document[] Rows, bool More,
    string[] Fields, IndexInfo[] Indexes, Dictionary<string, Relation> Relations)
{
    internal bool Scalar => Rows.Length == 0 ? Query.Scalar : Rows.All(row => row.Scalar);
    internal bool Indexed(string field) => field == Fields[0] || Indexes.Any(index => index.SortKey == field);
}

internal sealed partial class BrowserSession
{
    internal Task<CollectionSnapshot> ReadCollection(Browse query) => Invoke(() => Current.ReadCollection(query));
    internal Task<long> Save(Browse query, Document? document, IReadOnlyDictionary<string, string> changes) =>
        Invoke(() => Current.Commit([new(query, document, changes)], [])[0]);
    internal Task<string> ChangeIndex(string name, string field, IndexAction action) =>
        Invoke(() => Current.ChangeIndex(name, field, action));

    private static string PathOf(string field) => field.All(c => char.IsLetterOrDigit(c) || c == '_')
        ? "$." + field : "$." + JsonOutput.Quote(field);
    private sealed partial class Runtime
    {
        private static bool ValueColumn(Model model) => model.Primitive != "unknown" || model.Sequence || model.Tuple;

        internal CollectionSnapshot ReadCollection(Browse query)
        {
            string name = query.Name;
            if (!Database.CollectionExists(name)) throw new KeyNotFoundException($"Collection {name} no longer exists.");
            using var connection = Database.Connection.Borrow();
            var model = ReadModel(connection, name);
            var table = QuoteSqlIdentifier(name);
            var where = string.IsNullOrWhiteSpace(query.Filter) ? "" : $"WHERE ({query.Filter})";
            var fields = new HashSet<string>(model.Fields.Keys, StringComparer.Ordinal);
            if (!model.StoredId) fields.Remove("Id");
            var indexes = ReadIndexes(connection, name, model, fields);
            var key = query.Sort == "Id" && !query.StoredSort ? "Id" :
                query.Scalar && query.Sort == "Value" ? "jsonb_extract(Value,'$')" :
                FieldIndex.Resolve(model, query.Sort).ExpressionSql(query.Sort);
            var order = key + (query.Descending ? " DESC,Id DESC" : " ASC,Id");
            if (query.SearchIndex != null && query.Filter.Length > 0)
            {
                var hits = SearchPage(query);
                where = hits.Length == 0 ? "WHERE 0" : "WHERE Id IN (" + string.Join(",", hits) + ")";
                order = hits.Length == 0 ? "Id" : "CASE Id " +
                    string.Join(" ", hits.Select((id, rank) => $"WHEN {id} THEN {rank}")) + " END";
            }
            if (where.Length == 0 && query.StoredSort &&
                indexes.FirstOrDefault(index => index.SortKey == query.Sort) is { } ordering)
                table += " INDEXED BY " + QuoteSqlIdentifier(ordering.Name);
            var rows = new List<Document>();
            int known = fields.Count;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"SELECT Id,json(Value) FROM {table} {where} ORDER BY {order} " +
                    $"LIMIT {Browse.Limit + 1} OFFSET {(query.SearchIndex == null ? query.Offset : 0)}";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    string json = reader.GetString(1);
                    var value = ConvertValue(JsonNode.Parse(json), model, Direction.Display);
                    var obj = value as JsonObject ?? new JsonObject { ["Value"] = value };
                    fields.UnionWith(obj.Select(p => p.Key));
                    rows.Add(new(reader.GetInt64(0), json, obj, value is not JsonObject));
                }
            }
            if (fields.Count == 0 && ValueColumn(model))
            {
                fields.Add("Value");
                query = query with { Scalar = true };
            }
            if (!model.StoredId && !rows.Any(row => row.Values.ContainsKey("Id"))) fields.Remove("Id");
            if (fields.Count != known) indexes = ReadIndexes(connection, name, model, fields);
            var relations = ReadRelations(connection, name);
            fields.UnionWith(relations.Keys);
            LoadCaptions(connection, name, rows, relations);
            return new(query, model, rows.Take(Browse.Limit).ToArray(), rows.Count > Browse.Limit,
                [fields.Contains("Id") ? "Row Id" : "Id", .. fields], indexes, relations);
        }

        private long Save(SqliteConnection connection, DocumentEdit edit, out HashSet<GraphNode> previous)
        {
            var (query, document, changes) = edit;
            string name = query.Name;
            var model = ReadModel(connection, name);
            var table = QuoteSqlIdentifier(name);
            bool scalar = document?.Scalar ?? (query.Scalar || model.Primitive != "unknown" && model.Fields.Count == 0);
            var body = edit.Body ?? document?.Values.DeepClone().AsObject() ?? new JsonObject();
            foreach (var (field, text) in changes)
                body[field] = Input(scalar ? model : model.Field(field), text);
            if (model.KeyName is { } key && body[key] == null) throw new InvalidOperationException($"Enter the document key {key}.");
            model.ValidateDictionaries(scalar ? body["Value"] : body);
            var json = EditedValue(connection, document, body, model, scalar);
            previous = document == null ? [] : ReadGraphLinks(connection, name, document.Id);
            using var command = connection.CreateCommand();
            command.Parameters.AddWithValue("@value", json);
            if (document == null)
                command.CommandText = $"INSERT INTO {table}(Value) VALUES(jsonb(@value)) RETURNING Id";
            else
            {
                command.CommandText = $"UPDATE {table} SET Value=jsonb(@value) WHERE Id=@id AND json(Value)=@original RETURNING Id";
                command.Parameters.AddWithValue("@id", document.Id);
                command.Parameters.AddWithValue("@original", document.Original);
            }
            var id = (long)(command.ExecuteScalar() ??
                throw new DocumentConflict(name, document!.Id, "The stored document changed. Review the proposed update."));
            var relations = ReadRelations(connection, name);
            SyncReferences(connection, name, id, relations);
            foreach (var (field, links) in edit.Links)
                if (links.Relation.Many) SetLinks(connection, name, id, field, relations[field], links);
            return id;
        }

        private static string EditedValue(SqliteConnection db, Document? original, JsonObject body, Model model, bool scalar)
        {
            if (scalar)
            {
                if (body.Count != 1 || !body.ContainsKey("Value")) throw new FormatException("Supply the document value.");
                return ConvertValue(body["Value"]?.DeepClone(), model, Direction.Editor, db,
                    original != null ? JsonNode.Parse(original.Original) : null)?.ToJsonString() ?? "null";
            }
            // Never round-trip untouched values through formatted dates, decimal keys or alternate contracts.
            var stored = original == null ? new JsonObject() : JsonNode.Parse(original.Original)!.AsObject();
            var resolved = model.Resolve(body);
            foreach (var key in stored.Select(pair => pair.Key).Except(body.Select(pair => pair.Key)).ToArray()) stored.Remove(key);
            foreach (var (key, value) in body)
            {
                if (stored.ContainsKey(key) && JsonNode.DeepEquals(original?.Values[key], value)) continue;
                var type = resolved.Field(key);
                if (type.Many) throw new FormatException($"Choose related targets for {key}.");
                stored[key] = ConvertValue(value?.DeepClone(), type, Direction.Editor, db, stored[key]);
            }
            model.NormalizeCase(stored);
            return stored.ToJsonString();
        }

        private static JsonNode? Input(Model type, string text)
        {
            if ((type.Optional || type.Reference) && text == "null") return null;
            type = type.Value;
            if (Temporal.TryParse(type, text, out var stored)) return JsonValue.Create(stored);
            if (type.Name is "Decimal" or "BigInteger" || type.Primitive == "string") return JsonValue.Create(text);
            var input = JsonNode.Parse(text);
            var expected = type.Primitive;
            if (expected == "boolean" && input?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                throw new FormatException("Choose true or false.");
            if ((expected is "number" or "bigint" || type.Reference) && input?.GetValueKind() != JsonValueKind.Number)
                throw new FormatException($"Enter a {type.Label} value.");
            return input;
        }
    }
}
