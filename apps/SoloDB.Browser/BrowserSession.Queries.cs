using System.Text.Json;
using QuickJS.Aot;
using SoloDatabase;
using DocumentValue = SoloDatabase.JsonSerializator.JsonValue;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private readonly Dictionary<string, Func<int, int, IEnumerable<DocumentValue>>> _compiled = new(StringComparer.Ordinal);

        private JsValue? Visit(JsCall call)
        {
            string name = _engine.ToString(call.Arg(0));
            long receiver = _engine.ToInt64(call.Arg(1));
            var collection = Collection(receiver, name);
            int offset = _engine.ToInt32(call.Arg(2));
            int limit = _engine.ToInt32(call.Arg(3));
            var visitor = call.Arg(4);
            bool raw = _engine.ToBoolean(call.Arg(5));
            var source = _engine.ToString(call.Arg(6));

            bool Accept(string json, long id = 0)
            {
                using var scope = _engine.OpenScope();
                return _engine.ToBoolean(_engine.Call(visitor, null, _engine.From(json), _engine.From(id.ToString(Invariant))));
            }

            if (source == "rows" || source == "compiled" && (raw || ModelFor(name).CustomId || !ModelFor(name).PhysicalId))
            {
                using var db = collection.GetInternalConnection();
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT Id,json(Value) FROM {QuoteSqlIdentifier(name)} ORDER BY Id " +
                    $"LIMIT {limit} OFFSET {offset}";
                using var rows = command.ExecuteReader();
                while (rows.Read())
                {
                    long id = rows.GetInt64(0);
                    if (!Accept(ScriptRow(name, id, rows.GetString(1), raw), id)) break;
                }
            }
            else if (source == "compiled")
            {
                var rows = Compiled(collection, receiver)(offset, limit < 0 ? int.MaxValue : limit);
                foreach (var item in rows)
                    if (!Accept(ScriptDocument(name, item, raw))) break;
            }
            else
            {
                using var search = JsonDocument.Parse(source);
                var args = search.RootElement;
                var query = Query(args[1]);
                var hits = args[0].ValueKind == JsonValueKind.Null
                    ? collection.Search(query) : collection.SearchIn(args[0].GetString()!, query);
                // The untyped search projection assigns Id from the physical column.
                // Fetch the original body so a stored member of the same name is retained.
                using var db = collection.GetInternalConnection();
                using var read = db.CreateCommand();
                read.CommandText = $"SELECT json(Value) FROM {QuoteSqlIdentifier(name)} WHERE Id=@id";
                var key = read.Parameters.AddWithValue("@id", 0L);
                foreach (var hit in Page(hits, offset, limit))
                {
                    long id = long.Parse(hit.Item["Id"].ToJsonString(), Invariant);
                    key.Value = id;
                    if (read.ExecuteScalar() is not string json) continue;
                    string item = ScriptRow(name, id, json, raw);
                    if (!Accept("{\"Item\":" + item + ",\"Score\":" + hit.Score.ToString("R", Invariant) + "}")) break;
                }
            }
            return _engine.Undefined;
        }

        private static IQueryable<T> Page<T>(IQueryable<T> source, int offset, int limit)
        {
            if (offset != 0) source = source.Skip(offset);
            return limit < 0 ? source : source.Take(limit);
        }

        private Func<int, int, IEnumerable<DocumentValue>> Compiled(ISoloDBCollection<DocumentValue> collection, long receiver)
        {
            if (receiver == 0 && _compiled.TryGetValue(collection.Name, out var existing)) return existing;
            var query = collection.Compile((IQueryable<DocumentValue> rows, int skip, int take) => rows.Skip(skip).Take(take));
            if (receiver == 0) _compiled.Add(collection.Name, query);
            return query;
        }

        private static SearchQuery Query(JsonElement specification)
        {
            if (specification.ValueKind == JsonValueKind.String) return SearchQuery.AllWords(specification.GetString()!);
            string text = specification.GetProperty("Text").GetString()!;
            return specification.GetProperty("Kind").GetString() switch
            {
                "AllWords" => SearchQuery.AllWords(text),
                "Phrase" => SearchQuery.Phrase(text),
                "Prefix" => SearchQuery.Prefix(text),
                "TypeAhead" => SearchQuery.TypeAhead(text),
                "LiteralChunks" => SearchQuery.LiteralChunks(text),
                "Fts5Syntax" => SearchQuery.Fts5Syntax(text),
                _ => throw new ArgumentException("Unknown SoloDB search kind.")
            };
        }
    }
}
