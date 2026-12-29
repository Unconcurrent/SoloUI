using System.Globalization;

namespace SoloDB.Browser;

internal readonly record struct SQLiteInput(string Kind, string Text)
{
    internal object Parse() => Kind switch
    {
        "NULL" => DBNull.Value,
        "TEXT" => Text,
        "INTEGER" => long.Parse(Text, NumberStyles.Integer, CultureInfo.InvariantCulture),
        "REAL" when double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
            double.IsFinite(number) => number,
        "REAL" => throw new FormatException("Enter a finite real number using a decimal point."),
        "BLOB" => Convert.FromHexString(Text.StartsWith("X'", StringComparison.OrdinalIgnoreCase) && Text.EndsWith('\'')
            ? Text[2..^1] : Text),
        _ => throw new FormatException("Choose a SQLite storage class.")
    };
}

internal sealed partial class BrowserSession
{
    internal Task WriteRow(SQLiteTable table, SQLiteRow? original, IReadOnlyDictionary<int, SQLiteInput> edits,
        bool delete = false) => Invoke(() =>
    {
        Current.WriteRow(table, original, edits, delete);
        return true;
    });

    private sealed partial class Runtime
    {
        internal void WriteRow(SQLiteTable table, SQLiteRow? original, IReadOnlyDictionary<int, SQLiteInput> edits, bool delete)
        {
            if (table.Session != _sessionIdentity) throw new InvalidOperationException("The database changed. Reopen the row.");
            if (table.ReadOnly != null) throw new InvalidOperationException(table.ReadOnly);
            if (delete && original == null) throw new InvalidOperationException("Select a row to delete.");
            if (!delete && original != null && edits.Count == 0) throw new InvalidOperationException("No changes to save.");
            string target = "main." + QuoteSqlIdentifier(table.Query.Name);
            using var transaction = SQLite.BeginTransaction();
            if (SchemaVersion() != table.SchemaVersion) throw new InvalidOperationException("Schema changed. Refresh before editing.");
            using var command = SQLite.CreateCommand();
            command.Transaction = transaction;
            string predicate = "";
            if (original != null)
            {
                using var check = SQLite.CreateCommand();
                check.Transaction = transaction;
                string Match(string column, object value)
                {
                    string parameter = "@key" + check.Parameters.Count.ToString(CultureInfo.InvariantCulture);
                    check.Parameters.AddWithValue(parameter, value);
                    command.Parameters.AddWithValue(parameter, value);
                    return QuoteSqlIdentifier(column) + " IS " + parameter;
                }
                predicate = table.RowId != null ? Match(table.RowId, original.RowId!.Value) :
                    string.Join(" AND ", table.Key.Select(i =>
                    {
                        var cell = original.Cells[i];
                        return Match(table.Columns[i].Name, new SQLiteInput(cell.Kind, cell.Display).Parse());
                    }));
                if (predicate.Length == 0) throw new InvalidOperationException("No unique row identity.");
                check.CommandText = $"SELECT * FROM {target} WHERE {predicate}";
                using var current = check.ExecuteReader();
                if (!current.Read() || current.FieldCount != original.Cells.Length ||
                    original.Cells.Where((cell, i) => cell != SqlCell.Read(current.GetValue(i))).Any() || current.Read())
                    throw new InvalidOperationException("The row changed or disappeared. Refresh before saving.");
            }
            var columns = new List<string>();
            var values = new List<string>();
            var assignments = new List<string>();
            foreach (var (index, input) in edits)
            {
                var column = table.Columns[index];
                if (column.Generated) throw new InvalidOperationException("Generated columns are read-only.");
                string name = QuoteSqlIdentifier(column.Name);
                string arg = "@v" + index.ToString(CultureInfo.InvariantCulture);
                columns.Add(name);
                values.Add(arg);
                assignments.Add(name + "=" + arg);
                command.Parameters.AddWithValue(arg, input.Parse());
            }
            command.CommandText = delete ? $"DELETE FROM {target} WHERE {predicate}" :
                original != null ? $"UPDATE OR ABORT {target} SET {string.Join(",", assignments)} WHERE {predicate}" :
                edits.Count == 0 ? $"INSERT OR ABORT INTO {target} DEFAULT VALUES" :
                $"INSERT OR ABORT INTO {target} ({string.Join(",", columns)}) VALUES ({string.Join(",", values)})";
            command.CommandText += " RETURNING *";
            using (var result = command.ExecuteReader())
            {
                if (!result.Read()) throw new InvalidOperationException("The row was not written.");
                foreach (var (index, input) in edits)
                {
                    var stored = SqlCell.Read(result.GetValue(index));
                    if (stored != SqlCell.Read(input.Parse()))
                        throw new InvalidOperationException($"{table.Columns[index].Name} would store {stored.Kind} " +
                            $"({stored.Display}). Choose the intended storage type. Changes rolled back.");
                }
                if (result.Read()) throw new InvalidOperationException("Multiple affected rows. Changes rolled back.");
            }
            transaction.Commit();
        }
    }
}
