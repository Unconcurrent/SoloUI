using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private sealed record ExitTarget(string? Database, int Tab);
    private sealed record ExitReview(string[] Work, ExitTarget? ReturnTo);

    private async Task CloseDatabase()
    {
        if (_currentFile == null || _opening || _saving) return;
        if (_running || !_workspaceTabs.Enabled)
        {
            SetStatus("Finish the current operation or stop the running command before closing the database.");
            return;
        }
        _opening = true;
        try
        {
            if (!await ConfirmExitWork(closeFile: true)) return;
            _revision++;
            _folderRequest++;
            _previewRequest++;
            _reviewRevision++;
            _workspaceTabs.Enabled = _collections.Enabled = false;
            _workspaceTabs.SelectedIndex = 0;
            _sql.Language = _typescript.Language = null;
            await _session.CloseDatabase();
            SetDatabaseMode(false);
            _currentFile = null;
            _closeDatabase.Visible = false;
            _drafts.Clear();
            _imports.Clear();
            UpdatePending();
            _history.Clear();
            ClearPage();
            BindNames([]);
            _sql.Text = _typescript.Text = _savedSql = _savedScript = _parameters.Text = "";
            SetResults(null);
            ClearOutput();
            _installed = [];
            _triggers.Items = _pending.Items = null;
            _source.Text = _types.Text = "";
            _fileEntries.Clear();
            _fileHistory.Clear();
            _linkedFiles = null;
            _selectedFileSystemPath = null;
            foreach (var node in _fileTree.Nodes.ToArray()) _fileTree.Nodes.Remove(node);
            ShowFileSource(null);
            ShowFileMessage("Open a database to browse its logical file system.");
            _changes.Text = _destination.Text = _filePath.Text = "";
            ClearEditorHistory();
            Title = "SoloDB Browser";
            _databaseLabel.Text = "Open a SoloDB or SQLite file to begin";
            _databaseLabel.ToolTipText = null;
            SetStatus("No database open");
            _openDatabase.Focus();
        }
        finally { _opening = false; }
    }

    private async Task<bool> ConfirmExitWork(bool closeFile = false)
    {
        var review = await BuildExitReview(closeFile);
        if (review.Work.Length == 0) return true;

        using var dialog = new Dialog
        {
            Title = closeFile ? "Close database — " + _currentFile : "SoloDB Browser — Work before exit",
            Size = new(Math.Min(720, Size.Width - 56), Math.Min(520, Size.Height - 56)),
            MinimumSize = new(520, 360)
        };
        var details = Area(true);
        details.WordWrap = true;
        details.ShowLineNumbers = false;
        details.Font = new("JetBrains Mono", 13);
        details.Text = "Closing now will discard or end this work:\n\n" +
            string.Join("\n", review.Work.Select(item => "• " + item)) +
            (closeFile ? "\n\nKeep work returns to this database. Discard closes this file only." :
                "\n\nKeep work returns to the relevant workspace. Discard listed work and exit closes SoloDB Browser.");

        string keepLabel = review.ReturnTo?.Tab switch
        {
            2 => "Keep and return to SQL",
            3 => "Keep and return to TypeScript",
            4 => "Keep and review triggers",
            5 => "Keep and review drafts",
            _ => "Keep work"
        };
        var keep = new Button { Text = keepLabel, Size = new(250, 30), Dock = Edges.Right, Style = ButtonStyle.Primary };
        keep.Click += (_, _) => { dialog.DialogResult = DialogResult.Cancel; return default; };
        var discard = new Button
        {
            Text = closeFile ? "Discard and close database" : "Discard listed work and exit",
            Size = new(230, 30),
            Dock = Edges.Right,
            Style = ButtonStyle.Destructive,
            Margin = new(6, 0)
        };
        discard.Click += (_, _) => { dialog.DialogResult = DialogResult.Yes; return default; };
        dialog.DefaultButton = dialog.CancelButton = keep;
        var footer = Bar(keep, discard);
        footer.Dock = Edges.Bottom;
        dialog.Controls.Add(new Panel
        {
            Dock = Edges.Fill,
            Padding = new(12),
            Controls = [Heading("WORK AT RISK"), footer, details]
        });

        var answer = await dialog.ShowDialogAsync(this);
        if (answer.IsSuccess && answer.Value == DialogResult.Yes) return true;
        await ReturnToExitWork(review.ReturnTo);
        return false;
    }

    private async Task<ExitReview> BuildExitReview(bool closeFile)
    {
        IReadOnlyList<ActiveTriggerSnapshot> triggers = _running ? [] : await _session.ListActiveTriggers();
        var work = new List<string>();
        ExitTarget? pending = AppendPendingExitWork(work);
        ExitTarget? current = AppendCurrentEditorExitWork(work);
        ExitTarget? saved = closeFile ? null : AppendSavedEditorExitWork(work);
        if (closeFile)
            triggers = triggers.Where(t => _savedEditors.Comparer.Equals(t.Database, _currentFile)).ToArray();
        foreach (var active in triggers)
            work.Add($"Handler ends at {(closeFile ? "close" : "exit")}  {active.Database}  " +
                $"{active.Trigger.Collection}.{active.Trigger.Event}");
        ExitTarget? returnTo = current ?? pending ?? saved;
        if (_running)
        {
            work.Add("A running SQL or TypeScript command will be stopped at exit.");
            returnTo ??= new(_currentFile, _runningScript ? 3 : 2);
        }
        returnTo ??= triggers.Count == 0 ? null : new(triggers[0].Database, 4);

        return new([.. work], returnTo);
    }

    private ExitTarget? AppendPendingExitWork(List<string> work)
    {
        foreach (var (key, _) in _drafts)
        {
            string id = key.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "new";
            work.Add($"Uncommitted document  {key.Name}  row {id}");
        }
        foreach (var item in _imports)
            work.Add($"Staged file import  {item.Source}  →  {item.Destination}");
        return _drafts.Count == 0 && _imports.Count == 0 ? null : new(_currentFile, 5);
    }

    private ExitTarget? AppendCurrentEditorExitWork(List<string> work)
    {
        if (_currentFile is not { } database) return null;
        string name = Path.GetFullPath(database);
        bool sqlDirty = _sql.Text != _savedSql || _parameters.Text.Length != 0;
        bool scriptDirty = _typescript.Text != _savedScript;
        if (_sql.Text != _savedSql) work.Add($"Unsaved SQL workspace text  {name}");
        if (_parameters.Text.Length != 0) work.Add($"SQL parameters are not saved with the query  {name}");
        if (_typescript.Text != _savedScript) work.Add($"Unsaved TypeScript workspace text  {name}");
        if (_workspaceTabs.SelectedIndex == 3 && scriptDirty) return new(database, 3);
        if (_workspaceTabs.SelectedIndex == 2 && sqlDirty) return new(database, 2);
        if (sqlDirty) return new(database, 2);
        return scriptDirty ? new(database, 3) : null;
    }

    private ExitTarget? AppendSavedEditorExitWork(List<string> work)
    {
        ExitTarget? returnTo = null;
        foreach (var (database, editor) in _savedEditors)
        {
            if (database == _currentFile || !editor.Dirty) continue;
            string name = Path.GetFullPath(database);
            if (editor.Sql != editor.SavedSql) work.Add($"Unsaved SQL workspace text  {name}");
            if (editor.Parameters.Length != 0) work.Add($"Unsaved SQL parameters  {name}");
            if (editor.Script != editor.SavedScript) work.Add($"Unsaved TypeScript workspace text  {name}");
            returnTo ??= new(database, editor.Script != editor.SavedScript ? 3 : 2);
        }
        return returnTo;
    }

    private async Task ReturnToExitWork(ExitTarget? target)
    {
        if (target?.Database is { } database && !string.Equals(Path.GetFullPath(database), _currentFile,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            await OpenDatabaseAsync(database);
        if (target != null)
        {
            if (!_savedEditors.Comparer.Equals(target.Database, _currentFile) || target.Tab >= _workspaceTabs.Pages.Count) return;
            _workspaceTabs.SelectedIndex = target.Tab;
        }
        if (_workspaceTabs.SelectedIndex == 3) _typescript.Focus();
        else if (_workspaceTabs.SelectedIndex == 2) _sql.Focus();
        else RestoreFileStatusIfNeeded();
    }

    private void RestoreFileStatusIfNeeded()
    {
        if (_workspaceTabs.SelectedIndex == 1 && !_sqliteMode) RestoreFileStatus();
        else if (_workspaceTabs.SelectedIndex == 5) ShowDrafts();
    }
}
