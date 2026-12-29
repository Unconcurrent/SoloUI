using SoloDatabase.Data.Sqlite;

namespace SoloDB.Browser;

internal enum IndexAction { Create, Unique, Drop, Rebuild, Optimize, Verify, DropSearch }

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private static IndexInfo[] ReadIndexes(SqliteConnection connection, string name, Model model, HashSet<string> fields)
        {
            var table = QuoteSqlIdentifier(name);
            var indexes = new List<IndexInfo>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT s.name,s.sql,0,p."unique",NULL FROM sqlite_schema s
                    JOIN pragma_index_list(@name) p ON p.name=s.name
                    WHERE s.type='index' AND s.tbl_name=@name AND s.sql IS NOT NULL
                    UNION ALL
                    SELECT Name,Definition,1,0,
                           (SELECT group_concat(json_extract(value,'$.path'),', ') FROM json_each(Definition,'$.fields'))
                    FROM "SoloDB.SearchIndexes" WHERE Collection=@name
                    """;
                command.Parameters.AddWithValue("@name", name);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    indexes.Add(new(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4)));
            }
            // A new index may have no statistics while the older indexes already do.
            // Ask SQLite whether this index can supply the exact order, in either direction.
            foreach (var field in fields)
            {
                string expression = FieldIndex.Resolve(model, field).ExpressionSql(field);
                for (int i = 0; i < indexes.Count; i++)
                {
                    var index = indexes[i];
                    if (index.Search || !index.Definition.Contains(field, StringComparison.Ordinal) ||
                        index.Definition.Contains(" WHERE ", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!SupportsOrder(connection, table, expression, index.Name)) continue;
                    indexes[i] = index with { SortKey = field };
                    break;
                }
            }
            return indexes.ToArray();
        }

        private static bool SupportsOrder(SqliteConnection connection, string table, string expression, string index)
        {
            using var plan = connection.CreateCommand();
            plan.CommandText = $"EXPLAIN QUERY PLAN SELECT Id, json(Value) FROM {table} INDEXED BY {QuoteSqlIdentifier(index)} " +
                $"ORDER BY {expression}, Id LIMIT 101";
            using var detail = plan.ExecuteReader();
            bool ordered = false;
            while (detail.Read())
            {
                string line = detail.GetString(3);
                if (line.Contains("TEMP B-TREE", StringComparison.Ordinal)) return false;
                if (line.Contains("USING", StringComparison.Ordinal)) ordered = true;
            }
            return ordered;
        }

        private long[] SearchPage(Browse query)
        {
            var matches = Collection(0, query.Name).SearchIn(query.SearchIndex!, query.Filter);
            return Page(matches, query.Offset, Browse.Limit + 1).AsEnumerable()
                .Select(hit => long.Parse(hit.Item["Id"].ToJsonString(), Invariant)).ToArray();
        }

        internal string ChangeIndex(string name, string field, IndexAction action)
        {
            if (action == IndexAction.Drop)
            {
                using var connection = Database.Connection.Borrow();
                const string query = "SELECT COUNT(*) FROM sqlite_schema WHERE type='index' AND name=@field AND tbl_name=@name";
                if (connection.QueryFirst<long>(query, new { field, name }) != 1)
                    throw new InvalidOperationException("Index no longer exists.");
                connection.Execute($"DROP INDEX {QuoteSqlIdentifier(field)}");
                _compiled.Remove(name);
                return $"Dropped {field}.";
            }

            var collection = Collection(0, name);
            switch (action)
            {
                case IndexAction.Rebuild:
                    collection.RebuildSearchIndex(field);
                    return $"Rebuilt {field}.";
                case IndexAction.Optimize:
                    collection.OptimizeSearchIndex(field);
                    return $"Optimized {field}.";
                case IndexAction.Verify:
                    var report = collection.VerifySearchIndex(field);
                    return report.IsValid ? $"{field} is valid." : string.Join("\n", report.Findings.Select(f => f.Description));
                case IndexAction.DropSearch:
                    return collection.DropSearchIndexIfExists(field) ? $"Dropped {field}." : $"{field} no longer exists.";
                case IndexAction.Create:
                case IndexAction.Unique:
                    using (var connection = collection.GetInternalConnection())
                    {
                        var model = ReadModel(connection, name);
                        FieldIndex.Resolve(model, field).Apply(collection, [field], action);
                    }
                    return $"Indexed {name}.{field}.";
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        }
    }
}
