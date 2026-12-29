using System.Drawing;
using System.Text.Json;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloDB.Browser;

// Compiler, virtual declarations and database handles stay on the same owning worker as Run.
internal sealed partial class BrowserSession : ICodeLanguageProvider
{
    public ValueTask<CodeAnalysis> AnalyzeAsync(CodeRequest request, CancellationToken cancellationToken) => new(Invoke(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Current.Analyze(request, cancellationToken);
    }, CancellationToken.None));

    private sealed partial class Runtime
    {
        // data_version is meaningful on a single connection. Never write through this
        // observer or hold a transaction between requests. A commit on any other
        // connection invalidates the declarations, including commits from another app.
        private SoloDatabase.Data.Sqlite.SqliteConnection? _observer;
        private long _observed;
        private Dictionary<string, string>? _declarations;

        internal void EndObservation()
        {
            _observer?.Dispose();
            _observer = null;
            _declarations = null;
        }

        private Dictionary<string, string> CurrentDeclarations()
        {
            _observer ??= Database.Connection.Borrow();
            using var command = _observer.CreateCommand();
            command.CommandText = "PRAGMA data_version";
            long version = (long)command.ExecuteScalar()!;
            if (_declarations != null && version == _observed) return _declarations;
            LoadModels();
            _declarations = BuildDeclarations();
            _observed = version;
            return _declarations;
        }

        internal CodeAnalysis Analyze(CodeRequest request, CancellationToken token)
        {
            var declarations = CurrentDeclarations();
            token.ThrowIfCancellationRequested();
            using var response = _compiler.Value.Analyze(request.Text, request.Caret, request.Complete, declarations, "workspace.ts");
            token.ThrowIfCancellationRequested();
            var result = response.RootElement;
            return new CodeAnalysis
            {
                Symbol = result.GetProperty("symbol").GetString(),
                Signature = result.GetProperty("signature").GetString(),
                Documentation = result.GetProperty("documentation").GetString(),
                Colors = Classifications(result.GetProperty("colors"), request.Dark),
                Completions = result.GetProperty("completions").EnumerateArray().Select(entry =>
                    new CodeCompletion(entry[0].GetString()!, entry[1].GetString()!, entry[2].GetInt32(), entry[3].GetInt32())
                    {
                        Kind = entry[4].GetString(),
                        Type = entry[5].GetString(),
                        Signature = entry[6].GetString(),
                        Documentation = entry[7].GetString(),
                        Annotation = entry[7].GetString()?.Contains(", indexed", StringComparison.Ordinal) == true ? "Indexed" : null
                    }).ToArray(),
                Diagnostics = result.GetProperty("diagnostics").EnumerateArray().Select(entry =>
                    new CodeDiagnostic(entry[0].GetInt32(), entry[1].GetInt32(), entry[2].GetString()!)
                    { IsWarning = entry[3].GetBoolean() }).ToArray()
            };
        }

        private static Color SyntaxColor(string? kind, bool dark) => kind switch
        {
            "keyword" => dark ? Color.FromArgb(202, 156, 255) : Color.FromArgb(128, 83, 184),
            "string" or "string literal" => dark ? Color.FromArgb(255, 177, 131) : Color.FromArgb(174, 83, 50),
            "number" or "numeric literal" => dark ? Color.FromArgb(123, 221, 185) : Color.FromArgb(27, 122, 99),
            "comment" => dark ? Color.FromArgb(156, 187, 134) : Color.FromArgb(91, 126, 76),
            "function" or "member" => dark ? Color.FromArgb(124, 192, 255) : Color.FromArgb(29, 94, 161),
            "class" or "type" or "interface" or "enum" => dark ? Color.FromArgb(104, 217, 226) : Color.FromArgb(11, 113, 128),
            "property" or "enumMember" => dark ? Color.FromArgb(241, 200, 133) : Color.FromArgb(134, 83, 28),
            _ => Color.Empty
        };

        private static List<TextStyleRange> Classifications(JsonElement entries, bool dark)
        {
            var styles = new List<TextStyleRange>();
            foreach (var entry in entries.EnumerateArray())
            {
                var color = SyntaxColor(entry[2].GetString(), dark);
                if (!color.IsEmpty) styles.Add(new(entry[0].GetInt32(), entry[1].GetInt32(), color: color));
            }
            return styles;
        }
    }
}
