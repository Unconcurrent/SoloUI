using System.Text.Json;

namespace SoloDB.Browser;

internal readonly record struct SqlCell(string Kind, string Text)
{
    internal string Display { get; private init; } = Text;

    internal static SqlCell Read(object? value) => value switch
    {
        null or DBNull => new("NULL", "NULL"),
        byte[] bytes => new("BLOB", $"X'{Convert.ToHexString(bytes)}'"),
        string text => new("TEXT", JsonOutput.Quote(text)) { Display = text },
        double or float => new("REAL", Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!),
        _ => new("INTEGER", Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!)
    };
}

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        // A commit hook runs before the commit is durable. Keep it provisional until
        // statement completion, and let a rollback revoke it even on a failed COMMIT.
        // This connection is borrowed without a managed transaction for this batch alone.
        private sealed class SqlOutcomes : IDisposable
        {
            private readonly SQLitePCL.sqlite3 _handle;
            private readonly Action<string> _report;
            private bool _committing;
            private int _commits;
            private int _rollbacks;

            internal SqlOutcomes(SQLitePCL.sqlite3 handle, Action<string> report)
            {
                _handle = handle;
                _report = report;
                SQLitePCL.raw.sqlite3_commit_hook(handle, _ => { _committing = true; return 0; }, null);
                SQLitePCL.raw.sqlite3_rollback_hook(handle, _ => { _committing = false; _rollbacks++; }, null);
                SQLitePCL.raw.sqlite3_profile(handle, (SQLitePCL.strdelegate_profile)((_, _, _) =>
                {
                    if (!_committing) return;
                    _committing = false;
                    _commits++;
                }), null);
            }

            public void Dispose()
            {
                SQLitePCL.raw.sqlite3_profile(_handle, (SQLitePCL.strdelegate_profile?)null, null);
                SQLitePCL.raw.sqlite3_rollback_hook(_handle, null, null);
                SQLitePCL.raw.sqlite3_commit_hook(_handle, null, null);
                if (_commits == 1 && _rollbacks == 0) _report("SQL transaction committed.");
                else if (_commits == 0 && _rollbacks == 1) _report("SQL transaction rolled back.");
                else if (_commits + _rollbacks > 0)
                    _report($"SQL transactions: {_commits} committed, {_rollbacks} rolled back.");
                if (_committing) _report("SQL commit could not be confirmed.");
            }
        }

        internal SqlSnapshot ExecuteSql(string sql, string parameters)
        {
            using var borrowed = IsSQLite ? null : Database.Connection.Borrow();
            var connection = _sqlite ?? borrowed!;
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            if (!string.IsNullOrWhiteSpace(parameters))
            {
                using var input = JsonDocument.Parse(parameters);
                foreach (var p in input.RootElement.EnumerateObject())
                {
                    string key = p.Name.StartsWith('@') || p.Name.StartsWith(':') || p.Name.StartsWith('$') ? p.Name : "@" + p.Name;
                    object value = p.Value.ValueKind switch
                    {
                        JsonValueKind.Null => DBNull.Value,
                        JsonValueKind.Number when p.Value.TryGetInt64(out var n) => n,
                        JsonValueKind.Number => p.Value.GetDouble(),
                        JsonValueKind.True or JsonValueKind.False => p.Value.GetBoolean() ? 1L : 0L,
                        JsonValueKind.String => p.Value.GetString()!,
                        _ => throw new FormatException($"Use a scalar JSON value for {key}.")
                    };
                    command.Parameters.AddWithValue(key, value);
                }
            }

            using var outcomes = new SqlOutcomes(connection.Handle, Print);
            SqlSnapshot? result = null;
            var results = new List<SqlResult>();
            bool rolledBack;
            try
            {
                var token = _active?.Token ?? default;
                var handle = connection.Handle;
                // Retire the registration before rollback or returning this connection to the pool.
                using var interrupt = token.Register(() => SQLitePCL.raw.sqlite3_interrupt(handle));
                token.ThrowIfCancellationRequested();
                using var rows = command.ExecuteReader();
                do
                {
                    if (rows.FieldCount == 0) continue;
                    var columns = Enumerable.Range(0, rows.FieldCount).Select(rows.GetName).ToArray();
                    var values = new SqlRows(columns.Length);
                    results.Add(new(columns, values));
                    while (rows.Read())
                    {
                        token.ThrowIfCancellationRequested();
                        var cells = new SqlCell[columns.Length];
                        for (int i = 0; i < cells.Length; i++) cells[i] = SqlCell.Read(rows.GetValue(i));
                        values.Add(cells);
                    }
                } while (rows.NextResult());
                result = new(results.ToArray(), rows.RecordsAffected);
            }
            catch (SoloDatabase.Data.Sqlite.SqliteException error) when (error.SqliteErrorCode == SQLitePCL.raw.SQLITE_INTERRUPT)
            {
                throw new OperationCanceledException("SQL interrupted.", error, _active?.Token ?? default);
            }
            finally
            {
                rolledBack = SQLitePCL.raw.sqlite3_get_autocommit(connection.Handle) == 0;
                if (rolledBack || result == null)
                    foreach (var set in results) set.Rows.Dispose();
                if (rolledBack)
                {
                    using var rollback = connection.CreateCommand();
                    rollback.CommandText = "ROLLBACK";
                    rollback.ExecuteNonQuery();
                }
            }
            if (rolledBack)
                throw new InvalidOperationException("Unfinished transaction rolled back. Include COMMIT or ROLLBACK in the batch.");
            return result;
        }
    }
}
