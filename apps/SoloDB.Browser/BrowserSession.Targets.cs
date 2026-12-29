using System.Text.Json.Nodes;
using SoloDatabase.Data.Sqlite;
using static SoloDatabase.SQLiteTools.IDbConnectionExtensions;

namespace SoloDB.Browser;

internal sealed record Target(long Id, string Title, string Detail, bool Missing = false);
internal sealed record LinkEdit(Relation Relation, Target[] Original, Target[] Current)
{
    internal string Review(string field) =>
        $"{field} ({Relation.Target})\nStored  {Names(Original)}\nDraft   {Names(Current)}";
    internal static string Names(Target[] items) => items.Length == 0 ? "(none)" : string.Join(", ", items.Select(t => t.Title));
}

internal sealed partial class BrowserSession
{
    internal Task<Target[]> Targets(Relation relation, string search, int offset) =>
        Invoke(() => Current.Targets(relation, search, offset));
    internal Task<LinkEdit> Links(string owner, long? id, string field, Relation relation) =>
        Invoke(() => Current.Links(owner, id, field, relation));

    private sealed partial class Runtime
    {
        private sealed record Layout(string Table, string Owner, string Target, string Where);

        private static string LinkTableName(SqliteConnection db, string name, Relation relation)
        {
            if (relation.FileColumn != null) return "SoloDBFileSystemReference";
            bool source = StringComparer.Ordinal.Compare(name, relation.Target) <= 0;
            var canonical = "SoloDBRelLink_" + (source ? name + "_" + relation.Target : relation.Target + "_" + name);
            const string exists = "SELECT count(*) FROM sqlite_schema WHERE type='table' AND name=@canonical";
            bool shared = relation.Many && db.QueryFirst<long>(exists, new { canonical }) > 0;
            return shared ? canonical : "SoloDBRelLink_" + relation.Name;
        }

        private static Layout LinkLayout(SqliteConnection db, string name, Relation relation)
        {
            if (relation.FileColumn is { } column)
                return new("SoloDBFileSystemReference", "OwnerId", column, " AND OwnerCollection=@name AND Property=@field");
            bool source = StringComparer.Ordinal.Compare(name, relation.Target) <= 0;
            var canonical = "SoloDBRelLink_" + (source ? name + "_" + relation.Target : relation.Target + "_" + name);
            var tableName = LinkTableName(db, name, relation);
            bool shared = relation.Many && tableName == canonical;
            var table = QuoteSqlIdentifier(tableName);
            return shared && !source ? new(table, "TargetId", "SourceId", "") : new(table, "SourceId", "TargetId", "");
        }

        private static long[] LinkIds(SqliteConnection db, string name, long id, string field, Relation relation)
        {
            var (table, owner, target, where) = LinkLayout(db, name, relation);
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"SELECT {target} FROM {table} WHERE {owner}=@id{where} ORDER BY {target}";
            cmd.Parameters.AddWithValue("@id", id);
            if (where != "")
            {
                cmd.Parameters.AddWithValue("@name", name);
                cmd.Parameters.AddWithValue("@field", field);
            }
            var result = new List<long>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) result.Add(reader.GetInt64(0));
            return result.ToArray();
        }

        internal LinkEdit Links(string owner, long? id, string field, Relation relation)
        {
            if (!id.HasValue) return new(relation, [], []);
            using var db = Database.Connection.Borrow();
            var ids = LinkIds(db, owner, id.Value, field, relation);
            if (!relation.Many)
            {
                var value = db.QueryFirst<long?>($"SELECT jsonb_extract(Value,@path) FROM {QuoteSqlIdentifier(owner)} WHERE Id=@id",
                    new { id = id.Value, path = PathOf(field) });
                ids = value is > 0 ? [value.Value] : [];
            }
            var items = new List<Target>();
            foreach (var group in ids.Chunk(200))
            {
                var matches = ReadTargets(db, relation, group, "", 0).ToDictionary(t => t.Id);
                foreach (var key in group)
                    items.Add(matches.GetValueOrDefault(key) ?? new(key, $"Missing {relation.Target} {key}", "Target deleted", true));
            }
            var targets = items.ToArray();
            return new(relation, targets, targets);
        }

        private void LoadCaptions(SqliteConnection db, string owner, List<Document> rows, Dictionary<string, Relation> relations)
        {
            if (rows.Count == 0) return;
            foreach (var (field, link) in relations)
            {
                if (!link.Many)
                {
                    long Key(Document row) => long.TryParse(row.Values[field]?.ToString(), out var key) ? key : 0;
                    var keys = rows.Select(Key).Where(k => k > 0).Distinct().ToArray();
                    if (keys.Length == 0) continue;
                    var names = ReadTargets(db, link, keys, "", 0).ToDictionary(t => t.Id, t => t.Title);
                    foreach (var row in rows)
                        if (Key(row) is > 0 and var id) row.Captions[field] = names.GetValueOrDefault(id, $"Missing target {id}");
                    continue;
                }
                var (table, source, _, condition) = LinkLayout(db, owner, link);
                using var command = db.CreateCommand();
                command.CommandText = $"SELECT {source},COUNT(*) FROM {table} WHERE {source} IN " +
                    $"({string.Join(",", rows.Select(row => row.Id))}){condition} GROUP BY {source}";
                if (condition.Length != 0)
                {
                    command.Parameters.AddWithValue("@name", owner);
                    command.Parameters.AddWithValue("@field", field);
                }
                using var reader = command.ExecuteReader();
                var counts = new Dictionary<long, long>();
                while (reader.Read()) counts[reader.GetInt64(0)] = reader.GetInt64(1);
                foreach (var row in rows) row.Captions[field] = $"{counts.GetValueOrDefault(row.Id)} linked";
            }
        }

        internal Target[] Targets(Relation relation, string search, int offset)
        {
            using var db = Database.Connection.Borrow();
            return ReadTargets(db, relation, null, search, offset);
        }

        private Target[] ReadTargets(SqliteConnection db, Relation relation, long[]? ids, string search, int offset)
        {
            using var cmd = db.CreateCommand();
            string value = relation.FileColumn == null ? "json(Value)" : "FullPath";
            string where = ids != null ? $"Id IN ({string.Join(",", ids)})" :
                search == "" ? "1" : $"(instr(lower({value}),lower(@term)) > 0 OR CAST(Id AS TEXT)=@term)";
            if (search.Length > 0)
            {
                cmd.Parameters.AddWithValue("@term", search);
                if (relation.FileColumn == null && ModelFor(relation.Target).CustomId)
                {
                    JsonNode? stored = null;
                    try { stored = StoredKey(db, relation.Target, search, Direction.Editor); }
                    catch (Exception error) when (error is FormatException or OverflowException or ArgumentException
                        or System.Text.Json.JsonException)
                    {
                        // A free-text search need not be a complete key.
                    }
                    if (stored != null && KeyRow(db, relation.Target, stored) is { } match)
                    {
                        cmd.Parameters.AddWithValue("@match", match);
                        where += " OR Id=@match";
                    }
                }
            }
            var limit = ids != null ? "" : $" LIMIT 101 OFFSET {offset}";
            cmd.CommandText = $"SELECT Id,{value} FROM {QuoteSqlIdentifier(relation.Target)} WHERE {where} ORDER BY Id{limit}";
            var result = new List<Target>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                long key = reader.GetInt64(0);
                string text = reader.GetString(1);
                if (relation.FileColumn != null) result.Add(new(key, text, relation.Target));
                else
                {
                    var data = ConvertValue(JsonNode.Parse(text), ModelFor(relation.Target), Direction.Display);
                    var title = data is JsonObject obj ?
                        Document.Caption(obj, ModelFor(relation.Target), key, true) : $"Row Id {key}   {data}";
                    result.Add(new(key, title,
                        data?.ToJsonString(new() { WriteIndented = true }) ?? "null"));
                }
            }
            return result.ToArray();
        }

        private static void SetLinks(SqliteConnection db, string name, long id, string field, Relation relation, LinkEdit links)
        {
            if (relation != links.Relation) throw new InvalidOperationException($"The relationship {field} changed.");
            var before = LinkIds(db, name, id, field, relation);
            if (!before.SequenceEqual(links.Original.Select(t => t.Id).Order()))
                throw new DocumentConflict(name, id, $"Links in {field} changed. Review the proposed update.");
            var after = links.Current.Select(t => t.Id).ToHashSet();
            var (table, owner, target, where) = LinkLayout(db, name, relation);
            foreach (long key in before.Except(after))
                db.Execute($"DELETE FROM {table} WHERE {owner}=@id AND {target}=@key{where}", new { id, key, name, field });
            string columns = where.Length == 0 ? "" : ",OwnerCollection,Property,RefKind";
            string values = where.Length == 0 ? "" : ",@name,@field,'Many'";
            foreach (long key in after.Except(before))
                db.Execute($"INSERT INTO {table}({owner},{target}{columns}) VALUES(@id,@key{values})", new { id, key, name, field });
        }
    }
}
