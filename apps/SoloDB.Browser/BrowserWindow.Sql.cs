using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly BrowserTable _sqlGrid = new() { Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private readonly ComboBox _resultSets = new() { Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private readonly TextArea _sqlDetail = Area(true);
    private SqlSnapshot? _results;
    private readonly TextBox _parameters = new() { Dock = Edges.Fill, Placeholder = "Parameters  {\"threshold\":12}" };

    private Button CopyCell(TableView table) => Tool("Copy cell", "copy", "Copy the focused cell without headings.", () =>
    {
        int row = table.FocusedIndex, column = table.FocusedColumn;
        if (table.Items is { } cells && (uint)row < cells.Count && (uint)column < table.Columns.Count)
        {
            var text = table == _grid && _page != null && column > 0
                ? Display(_page.Rows[row], _page.Fields[column], _page.Contract, copy: true)
                : cells.GetCell(row, column);
            var result = Application.Current!.Clipboard.SetText(text ?? "");
            SetStatus(result.IsSuccess ? $"Copied {table.Columns[column].Header}." : result.Error.Message);
        }
        else SetStatus("Select a cell to copy.");
        return Task.CompletedTask;
    }, Edges.Left);

    private Panel SqlTools()
    {
        var issue = ActionButton("Problems", 116, () =>
        {
            var problems = _sql.Analysis?.Diagnostics;
            if (problems is { Count: > 0 })
                _sql.GoToDiagnostic(problems.FirstOrDefault(d => d.Start > _sql.CaretOffset) ?? problems[0]);
            return Task.CompletedTask;
        }, Edges.Left);
        issue.Visible = false;
        _sql.AnalysisChanged += (_, _) =>
        {
            var problems = _sql.Analysis?.Diagnostics;
            issue.Visible = problems is { Count: > 0 };
            if (issue.Visible)
            {
                issue.Text = $"Problems ({problems!.Count})";
                issue.ToolTipText = problems[0].Message + "   F8 goes to the next problem.";
            }
            return default;
        };
        var parameters = Tool("Find parameters", "list-plus", "Add missing SQL parameters to the JSON object.", () =>
        {
            _parameters.Text = BrowserSession.SqlLanguage.Parameters(_sql.Text, _parameters.Text);
            _parameters.Focus();
            return Task.CompletedTask;
        });
        return Bar(issue, parameters, _parameters);
    }

    private Panel BuildResults()
    {
        _resultSets.SelectionChanged += (_, _) => { ShowRows(); return default; };
        _sqlGrid.SelectionChanged += (_, _) => { ShowResultRow(); return default; };
        _sqlDetail.WordWrap = true;
        _sqlDetail.MinimumSize = new(298, 0);
        _sqlGrid.ToolTipText = "Select a row to inspect the complete values and SQLite types.";
        _parameters.ToolTipText = "Bind SQL parameters from a JSON object. Use @name in SQL.";
        return new Panel
        {
            Controls =
            [
                Bar(ActionButton("Export CSV…", 112, ExportResult),
                    ActionButton("Clear output", 115, () => { SetResults(null); return Task.CompletedTask; }),
                    CopyCell(_sqlGrid), _resultSets),
                new SplitView { Dock = Edges.Fill, First = _sqlGrid, Second = _sqlDetail, SplitterPosition = 562,
                    FixedPane = FixedPane.None }
            ]
        };
    }

    private SqlResult? ActiveResult => _results?.Results.ElementAtOrDefault(_resultSets.SelectedIndex);

    private void SetResults(SqlSnapshot? results, string message = "")
    {
        _results?.Dispose();
        _results = results;
        _sqlGrid.ClearRows();
        _resultSets.Items = results?.Results.Select((set, i) =>
            $"Result {i + 1}   {set.Count:N0} rows").ToArray() ?? [];
        _resultSets.Enabled = _resultSets.Items.Count > 0;
        _sqlDetail.Text = message;
        if (_resultSets.Items.Count == 0) return;
        _resultSets.SelectedIndex = _resultSets.Items.Count - 1;
        ShowRows();
    }

    private async Task ExportResult()
    {
        if (ActiveResult is not { } result) { SetStatus("Run a query and choose its result first."); return; }
        var chosen = await SaveFileDialog.ShowAsync(this, new SaveFileOptions { SuggestedName = "result.csv" });
        if (!chosen.IsSuccess || string.IsNullOrEmpty(chosen.Value) || result != ActiveResult) return;
        CheckExportPath(chosen.Value);
        _workspaceTabs.Enabled = false;
        _saving = true;
        try
        {
            await Task.Run(() =>
            {
                using var output = new StreamWriter(chosen.Value, false, System.Text.Encoding.UTF8);
                output.WriteLine(string.Join(",", result.Columns.Select(Csv)));
                foreach (var row in result.Rows)
                    output.WriteLine(string.Join(",", row.Select(c => c.Kind == "NULL" ? "" : Csv(c.Display))));
            });
            SetStatus($"Exported {result.Count:N0} rows to {chosen.Value}.");
        }
        finally { _workspaceTabs.Enabled = true; _saving = false; }
        static string Csv(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private void CheckExportPath(string path)
    {
        if (string.Equals(Path.GetFullPath(path), _currentFile, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a destination other than the open database.");
    }

    private void ShowRows()
    {
        if (ActiveResult is not { } data) return;
        _sqlGrid.Bind(new Cells(data.Rows.Count, (row, column) => data.Rows[row][column].Display),
            data.Columns.Select(name => Column(name, 74)));
        if (data.Rows.Count > 0) _sqlGrid.Select(0);
        ShowResultRow();
    }

    private void ShowResultRow()
    {
        if (ActiveResult is not { } data || (uint)_sqlGrid.FocusedIndex >= data.Rows.Count)
        {
            _sqlDetail.Text = "";
            return;
        }
        var row = data.Rows[_sqlGrid.FocusedIndex];
        _sqlDetail.Text = string.Join("\n\n", data.Columns.Select((key, i) => $"{key} ({row[i].Kind})\n{row[i].Display}"));
    }
}
