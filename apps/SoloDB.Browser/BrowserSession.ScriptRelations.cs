using System.Text.Json;
using System.Text.Json.Nodes;
using QuickJS.Aot;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;
using SoloDatabase.Data.Sqlite;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private JsValue? ReferenceCall(JsCall call)
        {
            var receiver = _engine.ToInt64(call.Arg(0));
            string name = _engine.ToString(call.Arg(1)), field = _engine.ToString(call.Arg(2));
            string operation = _engine.ToString(call.Arg(3));
            using var db = Collection(receiver, name).GetInternalConnection();
            var relation = ReadRelations(db, name)[field];
            if (operation == "key")
            {
                var key = StoredKey(db, relation.Target, _engine.ToString(call.Arg(4)), Direction.Store);
                var id = KeyRow(db, relation.Target, key) ?? throw new KeyNotFoundException($"No {relation.Target} matches {key}.");
                return _engine.From(id.ToString(Invariant));
            }
            long physical = long.Parse(_engine.ToString(call.Arg(4)), Invariant);
            if (operation == "many") return _engine.From(JsonOutput.Int64s(LinkIds(db, name, physical, field, relation)));
            if (relation.FileColumn == null)
            {
                var query = $"SELECT json(Value) FROM {QuoteSqlIdentifier(relation.Target)} WHERE Id=@physical";
                var json = db.QueryFirstOrDefault<string>(query, new { physical }) ??
                    throw new KeyNotFoundException($"Missing {relation.Target} {physical}.");
                return _engine.From(ScriptRow(relation.Target, physical, json, false));
            }
            var path = db.QueryFirstOrDefault<string>($"SELECT FullPath FROM {relation.Target} WHERE Id=@physical", new { physical })
                ?? throw new KeyNotFoundException($"Missing {relation.Target} {physical}.");
            var fs = ResolveDatabase(receiver).FileSystem;
            return _engine.From(relation.FileColumn == "FileId" ? JsonOutput.FileHeader(fs.GetAt(path)) :
                JsonOutput.DirectoryHeader(fs.GetDirAt(path)));
        }

        private void DescribeRelations(SqliteConnection db, string name)
        {
            var fields = new JsonObject();
            foreach (var (field, relation) in ReadRelations(db, name))
            {
                fields[field] = new JsonObject
                {
                    ["target"] = relation.Target,
                    ["key"] = ModelFor(name).Field(field).Value.Identity != null ? ModelFor(relation.Target).KeyName : null,
                    ["many"] = relation.Many,
                    ["file"] = relation.FileColumn
                };
            }
            var schema = JsonOutput.Quote(fields.ToJsonString());
            var key = JsonOutput.Quote(name);
            var action = ModelFor(name).StoredId ? "add" : "delete";
            _engine.Eval($"__contracts.set({key}, JSON.parse({schema})); __storedIds.{action}({key});");
        }

        private static void WriteLinks(SqliteConnection db, string name, long id, JsonElement argument,
            Dictionary<string, Relation> relations, bool raw)
        {
            var previous = raw ? [] : ReadGraphLinks(db, name, id);
            SyncReferences(db, name, id, relations);
            if (raw || argument.ValueKind != JsonValueKind.Object) return;
            foreach (var (field, relation) in relations)
            {
                if (!relation.Many || !argument.TryGetProperty(field, out var many) || !many.TryGetProperty("$__links", out var members))
                    continue;
                var before = members[0].EnumerateArray().Select(TargetId).ToArray();
                var after = members[1].EnumerateArray().Select(TargetId).ToArray();
                SetLinks(db, name, id, field, relation, new(relation, before, after));
            }
            if (ReadGraphLinks(db, name, id).Except(previous).Any())
                ValidateRelationGraph(db, name, id);
            static Target TargetId(JsonElement value) => new(long.Parse(value.GetString()!, Invariant), "", "");
        }

        private readonly record struct GraphNode(string Collection, long Id);

        private static string GraphScope(LinkRelation relation) => relation.FileColumn == null
            ? "" : " AND OwnerCollection=@owner AND Property=@property";

        private static void BindGraphScope(SqliteCommand command, LinkRelation relation)
        {
            if (relation.FileColumn == null) return;
            command.Parameters.AddWithValue("@owner", relation.Owner);
            command.Parameters.AddWithValue("@property", relation.Property);
        }

        private static HashSet<GraphNode> ReadGraphLinks(SqliteConnection db, string collection, long id)
        {
            var result = new HashSet<GraphNode>();
            foreach (var relation in ReadLinkRelations(db))
            {
                if (relation.Owner != collection) continue;
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT {relation.TargetColumn} FROM {QuoteSqlIdentifier(relation.Table)} " +
                    $"WHERE {relation.OwnerColumn}=@id" + GraphScope(relation);
                command.Parameters.AddWithValue("@id", id);
                BindGraphScope(command, relation);
                using var reader = command.ExecuteReader();
                while (reader.Read()) result.Add(new(relation.Target, reader.GetInt64(0)));
            }
            return result;
        }

        private static void ValidateRelationGraph(SqliteConnection db, string collection, long id)
        {
            const int maximumDepth = 10;
            var relations = ReadLinkRelations(db);
            var outgoing = new Dictionary<GraphNode, GraphNode[]>();
            var incoming = new Dictionary<GraphNode, GraphNode[]>();
            var visitingOut = new HashSet<GraphNode>();
            var visitingIn = new HashSet<GraphNode>();
            var outDepth = new Dictionary<GraphNode, int>();
            var inDepth = new Dictionary<GraphNode, int>();

            GraphNode[] Adjacent(GraphNode node, bool forward)
            {
                var cache = forward ? outgoing : incoming;
                if (cache.TryGetValue(node, out var found)) return found;
                var result = new HashSet<GraphNode>();
                if (!forward && node.Collection is ("SoloDBFileHeader" or "SoloDBDirectoryHeader"))
                    return [];
                foreach (var relation in relations)
                {
                    if (forward ? relation.Owner != node.Collection : relation.Target != node.Collection) continue;
                    using var command = db.CreateCommand();
                    var from = forward ? relation.OwnerColumn : relation.TargetColumn;
                    var to = forward ? relation.TargetColumn : relation.OwnerColumn;
                    var targetCollection = forward ? relation.Target : relation.Owner;
                    command.CommandText = $"SELECT {to} FROM {QuoteSqlIdentifier(relation.Table)} WHERE {from}=@id";
                    command.CommandText += GraphScope(relation);
                    command.Parameters.AddWithValue("@id", node.Id);
                    BindGraphScope(command, relation);
                    using var reader = command.ExecuteReader();
                    while (reader.Read()) result.Add(new(targetCollection, reader.GetInt64(0)));
                }
                found = result.ToArray();
                cache.Add(node, found);
                return found;
            }

            int Depth(GraphNode node, bool forward)
            {
                var depths = forward ? outDepth : inDepth;
                var visiting = forward ? visitingOut : visitingIn;
                if (depths.TryGetValue(node, out int known)) return known;
                if (!visiting.Add(node)) throw RelationGraphError();
                int longest = 0;
                foreach (var next in Adjacent(node, forward))
                    longest = Math.Max(longest, checked(1 + Depth(next, forward)));
                visiting.Remove(node);
                if (longest > maximumDepth) throw RelationGraphError();
                depths.Add(node, longest);
                return longest;
            }

            var root = new GraphNode(collection, id);
            if (Depth(root, true) + Depth(root, false) > maximumDepth) throw RelationGraphError();

            static InvalidOperationException RelationGraphError() =>
                new("Reference mutation creates a cycle or a path exceeding 10 reference hops.");
        }
    }
}
