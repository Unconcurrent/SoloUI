using SoloDatabase.Data.Sqlite;

namespace SoloDB.Browser;

internal sealed record TableQuery(string Name, int Offset = 0, int Sort = -1, bool Descending = false);
internal sealed record SQLiteColumn(string Name, string Type, int Key, bool Required, string? Default, bool Generated)
{
    internal string Description => $"{Name}  {(Type.Length == 0 ? "untyped" : Type)}" +
        (Key > 0 ? $"  PK {Key}" : "") + (Required ? "  NOT NULL" : "") +
        (Generated ? "  generated" : "") + (Default == null ? "" : $"  DEFAULT {Default}");
}
internal sealed record SQLiteRow(long? RowId, SqlCell[] Cells);
internal sealed record SQLiteTable(TableQuery Query, string Kind, string Definition, SQLiteColumn[] Columns,
    string? RowId, SQLiteRow[] Rows, bool More, long SchemaVersion, string? ReadOnly, object Session)
{
    internal IEnumerable<int> Key => Columns.Index().Where(x => x.Item.Key > 0).OrderBy(x => x.Item.Key).Select(x => x.Index);
}

internal sealed partial class BrowserSession
{
    internal Task<SQLiteTable> ReadTable(TableQuery query) => Invoke(() => Current.ReadTable(query));

    private sealed partial class Runtime
    {
        private static readonly string[] _rowAliases = ["_rowid_", "rowid", "oid"];
        private SqliteConnection? _sqlite;
        private readonly object _sessionIdentity = new();
        internal bool IsSQLite => _sqlite != null;
        private SqliteConnection SQLite => _sqlite ?? throw new InvalidOperationException("Open a SQLite database first.");

        // Opening SoloDB runs migrations. Recognize its catalog and file system before allowing that constructor to run.
        private bool OpenSQLite(string path)
        {
            var options = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWrite,
                ForeignKeys = true,
                Pooling = false
            };
            _sqlite = new SqliteConnection(options.ConnectionString);
            _sqlite.Open();
            using (var check = SQLite.CreateCommand())
            {
                check.CommandText = """
                    SELECT count(*) FROM main.sqlite_schema WHERE type = 'table' AND name IN
                    ('SoloDBCollections','SoloDBDirectoryHeader','SoloDBFileHeader','SoloDBFileChunk',
                     'SoloDBFileMetadata','SoloDBDirectoryMetadata')
                    """;
                if ((long)check.ExecuteScalar()! != 6) return true;
                check.CommandText = """
                    SELECT EXISTS(SELECT 1 FROM pragma_table_info('SoloDBCollections') WHERE name='Name' AND type='TEXT')
                       AND EXISTS(SELECT 1 FROM pragma_table_info('SoloDBDirectoryHeader') WHERE name='FullPath')
                       AND EXISTS(SELECT 1 FROM pragma_table_info('SoloDBFileHeader') WHERE name='DirectoryId')
                    """;
                if ((long)check.ExecuteScalar()! == 0) return true;
            }
            SQLite.Dispose();
            _sqlite = null;
            return false;
        }

        private string[] TableNames()
        {
            using var command = SQLite.CreateCommand();
            command.CommandText = """
                SELECT name FROM pragma_table_list WHERE schema='main' AND type <> 'shadow' AND name NOT GLOB 'sqlite_*'
                ORDER BY type='view', name COLLATE NOCASE
                """;
            using var reader = command.ExecuteReader();
            var names = new List<string>();
            while (reader.Read()) names.Add(reader.GetString(0));
            return [.. names];
        }

        private long SchemaVersion()
        {
            using var command = SQLite.CreateCommand();
            command.CommandText = "PRAGMA main.schema_version";
            return (long)command.ExecuteScalar()!;
        }

        internal SQLiteTable ReadTable(TableQuery query)
        {
            long version = SchemaVersion();
            using var command = SQLite.CreateCommand();
            command.Parameters.AddWithValue("@name", query.Name);
            command.CommandText = "SELECT type,wr FROM pragma_table_list WHERE schema='main' AND name=@name";
            string kind;
            bool without;
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read()) throw new InvalidOperationException("Table no longer exists. Refresh the schema.");
                kind = reader.GetString(0);
                without = reader.GetInt32(1) != 0;
            }

            command.CommandText = """
                SELECT sql FROM main.sqlite_schema WHERE tbl_name=@name AND sql IS NOT NULL
                ORDER BY type IN ('table','view') DESC, type, name
                """;
            var definitions = new List<string>();
            using (var reader = command.ExecuteReader())
                while (reader.Read()) definitions.Add(reader.GetString(0) + ";");

            command.CommandText = """
                SELECT name,type,pk,"notnull",dflt_value,hidden FROM pragma_table_xinfo(@name,'main') WHERE hidden<>1 ORDER BY cid
                """;
            var fields = new List<SQLiteColumn>();
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    fields.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3) != 0,
                        reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetInt32(5) != 0));
            if (fields.Count == 0) throw new InvalidOperationException("No visible columns in this object.");
            string? identity = without || kind != "table" ? null : _rowAliases
                .FirstOrDefault(id => !fields.Any(f => f.Name.Equals(id, StringComparison.OrdinalIgnoreCase)));
            string? reason = kind != "table" ? $"Read-only {kind}" :
                identity == null && !without ? "Read-only • rowid is shadowed" :
                SQLitePCL.raw.sqlite3_db_readonly(SQLite.Handle, "main") != 0 ? "Read-only file" : null;
            var order = new List<string>();
            if ((uint)query.Sort < fields.Count)
                order.Add(QuoteSqlIdentifier(fields[query.Sort].Name) + (query.Descending ? " DESC" : " ASC"));
            if (identity != null) order.Add(identity);
            else order.AddRange(fields.Where(c => c.Key > 0).OrderBy(c => c.Key).Select(c => QuoteSqlIdentifier(c.Name)));
            string sort = order.Count == 0 ? "" : " ORDER BY " + string.Join(", ", order);
            using var page = SQLite.CreateCommand();
            string source = "main." + QuoteSqlIdentifier(query.Name);
            page.CommandText = $"SELECT {(identity == null ? "" : identity + ", ")}* FROM {source}{sort} LIMIT @limit OFFSET @offset";
            page.Parameters.AddWithValue("@limit", Browse.Limit + 1);
            page.Parameters.AddWithValue("@offset", query.Offset);
            var rows = new List<SQLiteRow>();
            bool more = false;
            using (var reader = page.ExecuteReader())
                while (reader.Read())
                {
                    if (rows.Count == Browse.Limit) { more = true; break; }
                    var cells = new SqlCell[fields.Count];
                    for (int i = 0; i < cells.Length; i++)
                        cells[i] = SqlCell.Read(reader.GetValue(i + (identity == null ? 0 : 1)));
                    rows.Add(new(identity == null ? null : reader.GetInt64(0), cells));
                }
            if (version != SchemaVersion()) throw new InvalidOperationException("Schema changed. Refresh and try again.");
            return new(query, kind, string.Join("\n\n", definitions), [.. fields], identity, [.. rows], more, version, reason,
                _sessionIdentity);
        }
    }
}
