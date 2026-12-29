using SoloUI;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private sealed record Editors(string Sql, string Script, string SavedSql, string SavedScript, string Parameters,
        bool SampleSql, bool SampleScript)
    {
        internal bool Dirty => Sql != SavedSql || Script != SavedScript || Parameters.Length != 0;
    }

    private readonly Dictionary<string, Editors> _savedEditors = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private string? _currentFile;
    private string _savedSql = "";
    private string _savedScript = "";
    private bool _sampleSql, _sampleScript;
    private void SwitchEditors(string file, string? firstCollection)
    {
        if (_currentFile != null) _savedEditors[_currentFile] = new(_sql.Text, _typescript.Text, _savedSql, _savedScript,
            _parameters.Text, _sampleSql && _sql.Text == _savedSql && _parameters.Text.Length == 0,
            _sampleScript && _typescript.Text == _savedScript);
        _currentFile = file;
        _changes.Text = _destination.Text = "";
        _savedEditors.Remove(file, out var saved);
        _parameters.Text = saved?.Parameters ?? "";
        var examples = BrowserSession.Examples(firstCollection, _session.IsSQLite);
        _sampleSql = saved?.SampleSql ?? true;
        _sampleScript = saved?.SampleScript ?? true;
        _sql.Text = _sampleSql ? examples.Sql : saved!.Sql;
        _typescript.Text = _sampleScript ? examples.Script : saved!.Script;
        _savedSql = _sampleSql ? examples.Sql : saved!.SavedSql;
        _savedScript = _sampleScript ? examples.Script : saved!.SavedScript;
        ClearEditorHistory();
        SetResults(null);
        ClearOutput();
    }

    private void ClearEditorHistory()
    {
        _sql.Document.ClearHistory();
        _typescript.Document.ClearHistory();
        _parameters.Document.ClearHistory();
        _destination.Document.ClearHistory();
        _filePath.Document.ClearHistory();
    }

    private async Task SaveEditor(bool script)
    {
        var editor = script ? _typescript : _sql;
        var file = _currentFile;
        var chosen = await SaveFileDialog.ShowAsync(this, new SaveFileOptions { SuggestedName = script ? "workspace.ts" : "query.sql" });
        if (!chosen.IsSuccess || string.IsNullOrEmpty(chosen.Value) || file != _currentFile) return;
        CheckExportPath(chosen.Value);
        string text = editor.Text;
        await File.WriteAllTextAsync(chosen.Value, text);
        if (file != _currentFile) return;
        SavedText(script, text);
        SetStatus($"Saved {chosen.Value}");
    }

    private async Task LoadEditor(bool script)
    {
        var editor = script ? _typescript : _sql;
        var file = _currentFile;
        var chosen = await OpenFileDialog.ShowAsync(this, new OpenFileOptions
        {
            Filters = [script ? new FileDialogFilter("TypeScript", "*.ts") : new FileDialogFilter("SQL", "*.sql"),
                new FileDialogFilter("All files", "*")]
        });
        if (!chosen.IsSuccess || string.IsNullOrEmpty(chosen.Value)) return;
        var text = await File.ReadAllTextAsync(chosen.Value);
        if (file != _currentFile) return;
        if (editor.Text == (script ? _savedScript : _savedSql)) await Replace();
        else await Confirm("Replace unsaved editor text?", Replace);

        Task Replace()
        {
            editor.Text = text;
            editor.Document.ClearHistory();
            SavedText(script, text);
            SetStatus($"Opened {chosen.Value}");
            return Task.CompletedTask;
        }
    }

    private void SavedText(bool script, string text)
    {
        if (script) { _savedScript = text; _sampleScript = false; }
        else { _savedSql = text; _sampleSql = false; }
    }
}
