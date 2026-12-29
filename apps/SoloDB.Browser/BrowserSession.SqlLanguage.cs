using System.Text.RegularExpressions;
using SQLitePCL;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    internal sealed class SqlLanguage(BrowserSession session) : ICodeLanguageProvider
    {
        public string LineComment => "--";

        internal static string Parameters(string sql, string json)
        {
            var input = string.IsNullOrWhiteSpace(json) ? new System.Text.Json.Nodes.JsonObject() :
                System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ??
                throw new FormatException("Use a JSON object for SQL parameters.");
            foreach (Match match in Runtime.SqlTokens().Matches(sql))
            {
                var name = match.Value;
                if (name.Length < 2 || name[0] is not ('@' or '$' or ':')) continue;
                if (name[0] == '@' && input.ContainsKey(name[1..])) continue;
                if (!input.ContainsKey(name)) input.Add(name, null);
            }
            return input.ToJsonString();
        }

        public ValueTask<CodeAnalysis> AnalyzeAsync(CodeRequest request, CancellationToken cancellationToken) =>
            new(session.Invoke(() => session.Current.SqlAnalysis(request, cancellationToken), CancellationToken.None));
    }

    private sealed partial class Runtime
    {
        private sealed record Symbol(string Name, string Group, string Type, string Description, string? Owner = null);
        private static readonly string[] _keywords =
            ("SELECT FROM AS WHERE ORDER BY ASC DESC UPDATE DELETE INSERT INTO VALUES SET JOIN LEFT RIGHT INNER OUTER CROSS ON " +
            "WITH RECURSIVE UNION ALL INTERSECT EXCEPT GROUP HAVING LIMIT OFFSET RETURNING DISTINCT CASE WHEN THEN ELSE END " +
            "IS NULL TRUE FALSE NOT OR AND IN EXISTS BETWEEN LIKE GLOB ESCAPE CAST COLLATE CREATE TABLE INDEX UNIQUE VIEW " +
            "DROP ALTER ADD COLUMN BEGIN IMMEDIATE COMMIT ROLLBACK SAVEPOINT RELEASE EXPLAIN QUERY PLAN PRAGMA OVER PARTITION " +
            "FILTER WINDOW REPLACE CONFLICT DO NOTHING DEFAULT PRIMARY KEY REFERENCES TEMP").Split(' ');

        [GeneratedRegex("""--[^\r\n]*|/\*[\s\S]*?(?:\*/|$)|'(?:''|[^'])*'?|"(?:""|[^"])*"?|\[[^\]]*\]|`[^`]*`|""" +
            """[@:$]?[\p{L}_][\p{L}\p{N}_$]*|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|\S""")]
        internal static partial Regex SqlTokens();

        private List<Symbol> Symbols(CancellationToken token)
        {
            var result = new List<Symbol>();
            using var borrowed = IsSQLite ? null : Database.Connection.Borrow();
            var db = _sqlite ?? borrowed!;
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT s.name,s.type,p.name,p.type,p.pk FROM sqlite_schema s
                JOIN pragma_table_xinfo(s.name,'main') p
                WHERE s.type IN ('table','view') AND s.name NOT GLOB 'sqlite_*' ORDER BY s.name,p.cid
                """;
            using (var reader = cmd.ExecuteReader())
            {
                string? previous = null;
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    string table = reader.GetString(0);
                    if (table != previous)
                    {
                        previous = table;
                        string detail = _models.ContainsKey(table) ? "SoloDB collection. Read its document with json(Value)." :
                            "SQLite " + reader.GetString(1);
                        result.Add(new(table, "table", reader.GetString(1), detail));
                    }
                    result.Add(new(reader.GetString(2), "column", reader.GetString(3),
                        table + (reader.GetInt32(4) > 0 ? " primary key" : " column"), table));
                }
            }
            cmd.CommandText = "SELECT DISTINCT name FROM pragma_function_list ORDER BY name";
            using var functions = cmd.ExecuteReader();
            while (functions.Read()) result.Add(new(functions.GetString(0), "function", "SQLite", "Available on the open connection."));
            return result;
        }

        internal CodeAnalysis SqlAnalysis(CodeRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var tokens = SqlTokens().Matches(request.Text).Cast<Match>().ToArray();
            var symbols = Symbols(token);
            var byName = symbols.ToLookup(s => s.Name, StringComparer.OrdinalIgnoreCase);
            var colors = new List<SoloUI.Text.TextStyleRange>();
            foreach (var word in tokens)
            {
                var text = word.Value;
                var kind = text[0] switch
                {
                    '\'' => "string",
                    '-' when text.StartsWith("--", StringComparison.Ordinal) => "comment",
                    '/' when text.StartsWith("/*", StringComparison.Ordinal) => "comment",
                    ':' or '@' or '$' => "property",
                    _ when char.IsDigit(text[0]) => "number",
                    _ when _keywords.Contains(text, StringComparer.OrdinalIgnoreCase) => "keyword",
                    _ => byName[Unquote(text)].FirstOrDefault()?.Group switch
                    {
                        "function" => "function",
                        "table" => "type",
                        _ => "property"
                    }
                };
                if (kind != "property" || text.Length > 1 || char.IsLetterOrDigit(text[0]))
                    colors.Add(new(word.Index, word.Length, color: SyntaxColor(kind, request.Dark)));
            }
            var current = tokens.FirstOrDefault(m => m.Index <= request.Caret && m.Index + m.Length >= request.Caret &&
                (char.IsLetterOrDigit(m.Value[0]) || m.Value[0] is '_' or '@' or '$' or ':'));
            var symbol = current == null ? null : byName[current.Value].FirstOrDefault();
            return new()
            {
                Colors = colors,
                Symbol = symbol == null ? null : $"{symbol.Name}  {symbol.Type}",
                Documentation = symbol?.Description,
                Diagnostics = PrepareSql(request.Text, tokens, token),
                Completions = request.Complete ? CompleteSql(request, current, tokens, symbols) : []
            };
        }

        private static string Unquote(string text)
        {
            if (text.Length < 2) return text;
            if (text[0] == '[' && text[^1] == ']') return text[1..^1];
            if (text[0] != text[^1] || text[0] is not ('"' or (char)96)) return text;
            string quote = text[..1];
            return text[1..^1].Replace(quote + quote, quote, StringComparison.Ordinal);
        }

        private static CodeCompletion[] CompleteSql(CodeRequest request, Match? word, Match[] tokens, List<Symbol> symbols)
        {
            int start = word?.Index ?? request.Caret;
            string prefix = request.Text[start..request.Caret];
            var before = tokens.TakeWhile(t => t.Index < start).ToArray();
            string? owner = before.Length >= 2 && before[^1].Value == "." ? Unquote(before[^2].Value) : null;
            bool from = before.LastOrDefault()?.Value.ToUpperInvariant() is "FROM" or "INTO" or "JOIN" or "UPDATE";
            if (before.Length >= 3 && string.Equals(owner, "main", StringComparison.OrdinalIgnoreCase) &&
                before[^3].Value.ToUpperInvariant() is "FROM" or "INTO" or "JOIN" or "UPDATE")
            {
                from = true;
                owner = null;
            }
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < tokens.Length; i++)
            {
                if (tokens[i - 1].Value.ToUpperInvariant() is not ("FROM" or "JOIN" or "UPDATE" or "INTO")) continue;
                if (i + 2 < tokens.Length && tokens[i + 1].Value == ".") i += 2;
                var name = Unquote(tokens[i].Value);
                tables.Add(name);
                int alias = i + 1;
                if (alias < tokens.Length && tokens[alias].Value.Equals("AS", StringComparison.OrdinalIgnoreCase)) alias++;
                if (alias < tokens.Length && string.Equals(Unquote(tokens[alias].Value), owner, StringComparison.OrdinalIgnoreCase))
                    owner = name;
            }
            symbols.AddRange(_keywords.Select(k => new Symbol(k, "keyword", "", "SQLite keyword")));
            return symbols.Where(s => s.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Where(s => owner == null ? !from || s.Group == "table" : owner.Equals(s.Owner, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => s.Owner != null && tables.Contains(s.Owner)).ThenBy(s => s.Group == "function")
                .DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s =>
                    new CodeCompletion(s.Name, s.Group is "column" or "table" ? QuoteSqlIdentifier(s.Name) : s.Name,
                        start, word?.Length ?? 0)
                    {
                        Kind = s.Group,
                        Type = s.Type,
                        Documentation = s.Description,
                        Signature = $"{s.Name}  {s.Type}"
                    }).ToArray();
        }

        private CodeDiagnostic[] PrepareSql(string text, Match[] words, CancellationToken token)
        {
            if (words.Length == 0) return [];
            using var borrowed = IsSQLite ? null : Database.Connection.Borrow();
            var db = _sqlite ?? borrowed!;
            var diagnostics = new List<CodeDiagnostic>();
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int start = 0, first = 0;
            for (int i = 0; i < words.Length; i++)
            {
                if (words[i].Value != ";" && i != words.Length - 1) continue;
                token.ThrowIfCancellationRequested();
                int end = words[i].Index + words[i].Length;
                string sql = text[start..end];
                // Semicolons inside a trigger do not terminate the CREATE statement.
                if (i != words.Length - 1 && raw.sqlite3_complete(sql) == 0) continue;
                var tokens = words[first..(i + 1)].Where(w => !w.Value.StartsWith("--", StringComparison.Ordinal)
                    && !w.Value.StartsWith("/*", StringComparison.Ordinal)).ToArray();
                first = i + 1;
                start = end;
                if (tokens.Length == 0 || tokens[0].Value.ToUpperInvariant() is ";" or "PRAGMA" or "EXPLAIN" or "ATTACH" or "DETACH")
                    continue;

                // Only prepare. The live schema cannot yet resolve names introduced earlier in this batch.
                int code = raw.sqlite3_prepare_v2(db.Handle, "EXPLAIN " + sql, out var statement);
                using (statement)
                {
                    if (code != raw.SQLITE_OK)
                    {
                        var message = raw.sqlite3_errmsg(db.Handle).utf8_to_string();
                        if (!DeferredName(message, declared))
                        {
                            var name = message.Split(':').Last().Trim().Split('.').Last();
                            var near = tokens.FirstOrDefault(w => Unquote(w.Value) == name ||
                                message.Contains("\"" + w.Value + "\"", StringComparison.Ordinal)) ?? tokens[0];
                            diagnostics.Add(new(near.Index, near.Length, message));
                            continue;
                        }
                    }
                    TrackDeclaration(tokens, declared);
                }
            }
            return diagnostics.ToArray();
        }

        private static bool DeferredName(string message, HashSet<string> declared)
        {
            if (!message.StartsWith("no such table:", StringComparison.Ordinal) &&
                !message.StartsWith("no such view:", StringComparison.Ordinal)) return false;
            var name = message[(message.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
            return declared.Contains(name) || declared.Contains(name.Split('.').Last());
        }

        private static void TrackDeclaration(Match[] tokens, HashSet<string> declared)
        {
            int pos = 0;
            bool Take(string keyword)
            {
                if (pos >= tokens.Length || !tokens[pos].Value.Equals(keyword, StringComparison.OrdinalIgnoreCase)) return false;
                pos++;
                return true;
            }
            string Name()
            {
                if (pos + 1 < tokens.Length && tokens[pos + 1].Value == ".") pos += 2;
                return pos < tokens.Length ? Unquote(tokens[pos++].Value).Trim('\'') : "";
            }
            bool create = Take("CREATE"), drop = Take("DROP");
            if (!create && !drop && !Take("ALTER")) return;
            if (create && !Take("TEMP") && !Take("TEMPORARY")) Take("VIRTUAL");
            if (!Take("TABLE") && !Take("VIEW")) return;
            if (Take("IF")) { Take("NOT"); Take("EXISTS"); }
            string name = Name();
            if (create) declared.Add(name);
            else if (drop) declared.Remove(name);
            else if (Take("RENAME") && Take("TO"))
            {
                declared.Remove(name);
                declared.Add(Name());
            }
        }
    }
}
