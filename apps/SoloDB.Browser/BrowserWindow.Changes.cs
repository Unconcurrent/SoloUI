using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly List<FileImport> _imports = [];
    private int PendingCount => _drafts.Count + _imports.Count;

    private Button _pendingReview = null!;

    private Button BuildPendingReview()
    {
        _pendingReview = ActionButton("Review changes", 164, ReviewChanges);
        UpdatePending();
        return _pendingReview;
    }

    private void UpdatePending()
    {
        _pendingReview.Visible = PendingCount > 0;
        _pendingReview.Text = $"Review changes ({PendingCount})";
        var documents = _drafts.Take(3).Select(p =>
            $"{p.Key.Name} {p.Key.Id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "new"}");
        var files = _imports.Take(2).Select(f => Path.GetFileName(f.Destination));
        _pendingReview.ToolTipText = "Review pending documents and imports together. " + string.Join(", ", documents.Concat(files));
    }

    private Task ReviewChanges()
    {
        _workspaceTabs.SelectedIndex = 5;
        ShowDrafts();
        return Task.CompletedTask;
    }

    private async Task ImportFile()
    {
        if (_linkedFiles != null) { SetStatus("Open a destination directory before importing."); return; }
        var path = SelectedFileEntry is { IsDirectory: true } directory ? directory.Path : _fileCurrentPath;
        var database = _currentFile;
        var chosen = await OpenFileDialog.ShowAsync(this, new OpenFileOptions { Title = $"Import into {path}" });
        if (!chosen.IsSuccess || string.IsNullOrEmpty(chosen.Value) || database != _currentFile) return;
        var item = await _session.PrepareImport(chosen.Value, path);
        if (database != _currentFile) return;
        if (_imports.Exists(entry => entry.Destination == item.Destination))
            throw new InvalidOperationException($"Already staged for import at {item.Destination}.");
        _imports.Add(item);
        UpdatePending();
        await NavigateFileSystemAsync(path, false, item.Destination);
        SetStatus($"Pending import. Review changes to store {item.Destination}.");
    }

    private async Task RefreshImports()
    {
        if (_imports.Count == 0) return;
        var pending = _imports.ToArray();
        var current = await _session.ResolveImports(pending);
        for (int i = 0; i < pending.Length; i++)
        {
            int index = _imports.IndexOf(pending[i]);
            if (index >= 0) _imports[index] = current[i];
        }
        UpdatePending();
    }

    private async Task ExportFile()
    {
        if (SelectedFileNode is not { } node || !_fileEntries.TryGetValue(node, out var entry) || entry.IsDirectory)
        {
            SetStatus("Select a stored file to export.");
            return;
        }
        if (entry.Staged != null) { SetStatus("This pending file is already on disk. Commit it to export from the database."); return; }
        var database = _currentFile;
        var chosen = await SaveFileDialog.ShowAsync(this, new SaveFileOptions { SuggestedName = Path.GetFileName(entry.Path) });
        if (!chosen.IsSuccess || string.IsNullOrEmpty(chosen.Value) || database != _currentFile) return;
        if (string.Equals(Path.GetFullPath(chosen.Value), database, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select a destination other than the open database.");
        await _session.Export(entry.Path, chosen.Value);
        SetStatus($"Exported {entry.Path} to {chosen.Value}");
    }

    private async Task CommitAll()
    {
        if (_saving || _opening || _running || PendingCount == 0) return;
        var edits = _drafts.Select(entry => entry.Value.Edit()).ToArray();
        var imports = _imports.ToArray();
        _saving = _stopCallback.Visible = true;
        _workspaceTabs.Enabled = _collections.Enabled = false;
        try
        {
            var ids = await _session.Commit(edits, imports);
            _drafts.Clear();
            _imports.Clear();
            ShowDrafts();
            await Reload();
            await NavigateFileSystemAsync(_fileCurrentPath, false, _selectedFileSystemPath, _linkedFiles);
            _changes.Text = "Committed together\n\n" + string.Join("\n",
                edits.Select((edit, i) => $"{edit.Query.Name}  row {ids[i]}")
                    .Concat(imports.Select(file => file.Destination)));
            SetStatus($"Committed    Documents {ids.Length}    Files {imports.Length}");
        }
        catch (DocumentConflict conflict) { ReviewConflict(conflict); }
        finally
        {
            _saving = _stopCallback.Visible = false;
            _workspaceTabs.Enabled = _collections.Enabled = true;
        }
    }
}
