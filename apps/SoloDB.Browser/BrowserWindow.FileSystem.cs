using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly Label _fileOrigin = Caption("Stored files");
    private readonly Label _fileGuidance = Caption("");
    private readonly TreeView _fileTree = new() { Dock = Edges.Fill };
    private readonly TextBox _filePath = new()
    {
        Placeholder = "Logical file system path",
        Dock = Edges.Fill,
        Font = new("JetBrains Mono", 13),
    };
    private readonly TextArea _filePreview = new()
    {
        Text = "Open a database to browse its logical file system.",
        Dock = Edges.Fill,
        ReadOnly = true,
        Font = new("JetBrains Mono", 13),
        ShowLineNumbers = true,
        WordWrap = false,
    };
    private readonly Dictionary<TreeNode, FileSystemEntrySnapshot> _fileEntries = [];
    private readonly Stack<FileLocation> _fileHistory = [];
    private Button _fileBack = null!, _fileOpen = null!, _fileGo = null!, _fileRefresh = null!;
    private Button _fileImport = null!, _fileExport = null!, _fileCopy = null!;
    private Button _fileNewFolder = null!, _fileMove = null!, _fileDelete = null!, _fileParent = null!;
    private FileLinks? _linkedFiles;
    private FileSource? _sourceLink;

    private void ShowFileSource(FileSource? source)
    {
        _sourceLink = source;
        _fileOrigin.Text = source == null ? "Stored files" : $"{source.Owner}  {source.Path}";
        _fileOrigin.ToolTipText = source == null ? "Files stored in this database." : $"File reference from {source.Owner}: {source.Path}";
    }
    private int _folderRequest;
    private int _previewRequest;
    private string _fileCurrentPath = "/";
    private string? _selectedFileSystemPath;

    private void ConfigureFileSystemEvents()
    {
        OnEnter(_filePath, GoFilePath);
        _filePath.TextChanged += (_, _) => { UpdateFileActions(); return default; };
        Activate(_fileTree, OpenSelectedFileSystemEntryAsync);
        _fileTree.SelectionChanged += (_, _) =>
        {
            if (SelectedFileNode is { } node && _fileEntries.TryGetValue(node, out var entry))
                _ = SelectFileSystemEntryAsync(entry);
            else
            {
                ++_previewRequest;
                _selectedFileSystemPath = null;
                UpdateFileActions();
                ShowFileMessage("Select a file to preview it, or a folder and choose Open folder to enter.");
            }
            return default;
        };
        UpdateFileActions();
    }

    private Panel BuildFileSystemPage()
    {
        _fileBack = Tool("Back", "arrow-left", "Return to the previous file location.", BackFileSystemAsync, Edges.Left);
        _fileOpen = ActionButton("Open folder", 118, OpenSelectedFileSystemEntryAsync);
        _fileGo = ActionButton("Go", 54, GoFilePath, style: ButtonStyle.Primary);
        _fileRefresh = Tool("Refresh", "refresh-cw", "Reload this folder and its preview.", () =>
            NavigateFileSystemAsync(_fileCurrentPath, false, _selectedFileSystemPath, _linkedFiles));
        var toolbar = Bar(_fileBack, _fileOpen, _fileGo, _fileRefresh, _filePath);
        _fileOrigin.Dock = Edges.Left;
        _fileOrigin.Size = new(240, 30);
        _fileGuidance.Dock = Edges.Fill;
        _fileImport = ActionButton("Import…", 84, ImportFile);
        _fileExport = ActionButton("Export…", 84, ExportFile);
        _fileCopy = Tool("Copy path", "copy", "Copy the selected logical path, or the open folder when nothing is selected.", CopyPath);
        var heading = Bar(_fileCopy, _fileExport, _fileImport, _fileOrigin, _fileGuidance);
        var panes = new SplitView
        {
            Dock = Edges.Fill,
            FixedPane = FixedPane.First,
            SplitterPosition = 330,
            First = new Panel
            {
                Padding = new(9),
                Controls = [new Label { Text = "DIRECTORIES AND FILES", Dock = Edges.Top, Size = new(0, 26) }, _fileTree],
            },
            Second = BuildPreview(),
        };
        return new Panel { Controls = [toolbar, heading, FileCommands(), panes] };
    }

    private Task GoFilePath()
    {
        if (_linkedFiles != null && NormalizeLogicalPath(_filePath.Text) != "/")
        {
            SetStatus("Linked entries only support returning to their root.");
            return Task.CompletedTask;
        }
        return NavigateFileSystemAsync(_filePath.Text, true, links: _linkedFiles);
    }

    private FileSystemEntrySnapshot? SelectedFileEntry =>
        SelectedFileNode is { } node ? _fileEntries.GetValueOrDefault(node) : null;

    private TreeNode? SelectedFileNode => _fileTree.FocusedIndex >= 0 && _fileTree.IsSelected(_fileTree.FocusedIndex)
        ? _fileTree.FocusedNode : null;

    private void UpdateFileActions()
    {
        if (_fileBack == null) return;
        var selected = SelectedFileEntry;
        UpdateFileNavigationActions();
        UpdateFileSelectionActions(selected);
        UpdateFileGuidance(selected);
        if (_workspaceTabs.SelectedIndex == 1) RestoreFileStatus();
    }

    private void UpdateFileNavigationActions()
    {
        bool databaseOpen = _currentFile != null;
        _fileBack.Enabled = _fileHistory.Count > 0;
        _fileBack.ToolTipText = _fileBack.Enabled ? "Return to the previous file location." :
            "No earlier file location in this navigation path.";
        bool linkedRoot = NormalizeLogicalPath(_filePath.Text) == "/";
        _fileGo.Enabled = databaseOpen && (_linkedFiles == null || linkedRoot);
        _fileGo.ToolTipText = _linkedFiles == null ? "Open the entered logical path." :
            "Linked entries only support returning to their root.";
        _fileRefresh.Enabled = databaseOpen;
        _fileParent.Enabled = databaseOpen && _fileCurrentPath != "/" && _linkedFiles == null;
        _fileParent.ToolTipText = _linkedFiles != null ? "Linked entries use / as their root." :
            _fileParent.Enabled ? $"Browse the parent of {_fileCurrentPath}." : "Already at the stored-files root.";
        _filePath.Enabled = databaseOpen;
    }

    private void UpdateFileSelectionActions(FileSystemEntrySnapshot? selected)
    {
        bool databaseOpen = _currentFile != null;
        bool directory = selected?.IsDirectory == true;
        bool file = selected is { IsDirectory: false };
        bool staged = selected?.Staged != null;
        _fileOpen.Enabled = selected != null;
        _fileOpen.Text = directory ? "Open folder" : "Preview file";
        _fileOpen.ToolTipText = directory ? $"Open folder {selected!.Path}." : selected is null ?
            "Select a file to preview it, or a folder to open it." : $"Preview {selected.Path}.";
        _fileImport.Enabled = databaseOpen && _linkedFiles == null;
        string importPath = directory ? selected!.Path : _fileCurrentPath;
        _fileImport.ToolTipText = _fileImport.Enabled ? $"Stage a file import into {importPath}." :
            "Return to the stored-files root to choose an import destination.";
        _fileExport.Enabled = file && !staged;
        _fileExport.ToolTipText = _fileExport.Enabled ? $"Copy {selected!.Path} to a local file." :
            staged ? "This import is already on disk; commit it before exporting from the database." :
            "Select a stored file to export.";
        _fileCopy.Enabled = databaseOpen;
        _fileNewFolder.Enabled = databaseOpen && _linkedFiles == null;
        _fileNewFolder.ToolTipText = _fileNewFolder.Enabled ? $"Create a folder inside {importPath}." :
            "Return to the stored-files root before creating a folder.";
        _fileMove.Enabled = selected != null && !staged && _linkedFiles == null;
        _fileMove.ToolTipText = _fileMove.Enabled ? $"Move or rename {selected!.Path} to the entered destination." :
            _linkedFiles != null ? "Return to stored files before moving an entry." :
            staged ? "Commit the imported file before moving it." : "Select a stored entry to move or rename.";
        _fileDelete.Enabled = selected != null;
        _fileDelete.Text = staged ? "Discard import" : "Delete entry";
        _fileDelete.ToolTipText = staged ? $"Remove the staged import to {selected!.Path}." :
            selected == null ? "Select a stored entry or staged import first." :
            $"Delete {selected.Path} from this database.";
    }

    private void UpdateFileGuidance(FileSystemEntrySnapshot? selected)
    {
        (_fileGuidance.Text, _fileGuidance.ToolTipText) = selected switch
        {
            { IsDirectory: true } => ("Folder  ·  Open or add items here",
                $"{selected.Path}: Open enters this folder. New folder and Import use this folder as the destination. " +
                BackAvailability()),
            { IsDirectory: false, Staged: not null } => ("Import  ·  Commit or discard in Drafts",
                $"Pending import from {selected.Staged.Source} to {selected.Path}. The source remains on disk. " +
                "Commit it from Drafts to store it in this database, or discard the staged import. " +
                BackAvailability()),
            { IsDirectory: false } => ("File  ·  Preview, export, move or delete",
                $"{selected.Path}: Preview, export, move or delete this entry. New imports go to {_fileCurrentPath}. " +
                BackAvailability()),
            _ => _linkedFiles == null
                ? ("Select a file or folder, or enter a path",
                    "Select a file to preview it, or a folder to open it. Enter a path and choose Go to navigate. " +
                    BackAvailability())
                : ("Linked files  ·  Select an entry or Go to /",
                    "Import, create and move are unavailable here. Select an entry to preview it, or enter / " +
                    "and choose Go to return to the linked root.")
        };

        string BackAvailability() => _fileHistory.Count > 0
            ? "Back returns to the previous file location."
            : "There is no earlier location in this navigation path.";
    }

    private void RestoreFileStatus()
    {
        string selected = _selectedFileSystemPath == null ? "No entry selected" : $"Selected {_selectedFileSystemPath}";
        int directories = _fileEntries.Values.Count(entry => entry.IsDirectory);
        int files = _fileEntries.Count - directories;
        string folderCount = CountLabel(directories, "folder", "folders");
        string fileCount = CountLabel(files, "file", "files");
        SetStatus($"Files  {folderCount}  ·  {fileCount}");
        _status.ToolTipText = $"{_fileCurrentPath}  ·  {selected}  ·  {_fileGuidance.ToolTipText}";
    }

    private async Task NavigateFileSystemAsync(string requestedPath, bool remember,
        string? restoreSelection = null, FileLinks? links = null)
    {
        var request = ++_folderRequest;
        Folder folder;
        try { folder = await _session.ListFileSystem(NormalizeLogicalPath(requestedPath), links); }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (request == _folderRequest) SetStatus(error.Message);
            return;
        }
        if (request != _folderRequest) return;
        if (remember) _fileHistory.Push(new(_fileCurrentPath, _selectedFileSystemPath, _linkedFiles));
        _linkedFiles = links;
        ++_previewRequest;
        var (path, selected, entries) = folder;
        if (links == null)
        {
            var staged = _imports.Where(f => ParentPath(f.Destination) == path)
                .Select(f => new FileSystemEntrySnapshot(Path.GetFileName(f.Destination), f.Destination, false, 0, f.Length, f));
            entries = [.. staged, .. entries];
        }
        restoreSelection ??= selected;
        int selectedIndex = restoreSelection == null ? -1 : Array.FindIndex(entries, entry => entry.Path == restoreSelection);
        _fileCurrentPath = path;
        _filePath.Text = links == null ? path : "";
        _filePath.Placeholder = links == null ? "Logical file system path" : "Linked entries  Go to / for the root";
        _selectedFileSystemPath = selectedIndex < 0 ? null : restoreSelection;
        _fileEntries.Clear();
        foreach (var old in _fileTree.Nodes.ToArray()) _fileTree.Nodes.Remove(old);
        foreach (var entry in entries)
        {
            var node = new TreeNode(entry.Name)
            {
                Icon = SoloUI.Drawing.Lucide.Get(entry.IsDirectory ? "folder" : "file"),
                Detail = entry.Staged != null ? "Pending" : entry.IsDirectory ? "Folder" : $"{entry.Length:N0} B",
            };
            _fileTree.Nodes.Add(node);
            _fileEntries[node] = entry;
        }
        UpdateFileActions();
        ShowFileMessage(entries.Length == 0
            ? $"{path}\n\nThis folder is empty. Use New folder or Import to add items."
            : $"{path}\n\nSelect a file to preview it, or a folder and choose Open folder to enter.");
        if (selectedIndex >= 0)
        {
            _fileTree.Select(selectedIndex);
            _fileTree.ScrollIntoView(selectedIndex);
        }
        RestoreFileStatus();
    }

    private async Task SelectFileSystemEntryAsync(FileSystemEntrySnapshot entry)
    {
        int version = ++_previewRequest;
        _selectedFileSystemPath = entry.Path;
        ResetPreview();
        UpdateFileActions();
        if (entry.IsDirectory)
        {
            ShowFileMessage($"Folder  {entry.Path}\n\nChoose Open folder to enter this location.");
            SetStatus($"Selected logical directory {entry.Path}.");
            return;
        }
        try
        {
            var file = entry.Staged == null ? await _session.ReadFile(entry.Path) : await BrowserSession.ReadImport(entry.Staged, 0);
            if (version != _previewRequest) return;
            await ShowFilePreview(file, 0, version);
            if (version != _previewRequest) return;
            SetStatus(entry.Staged == null ? entry.Path : $"Pending import from {entry.Staged.Source}");
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (version != _previewRequest) return;
            ShowFileMessage(error.Message);
            SetStatus("File preview failed: " + error.Message);
        }
    }

    private Task CopyPath()
    {
        var result = Application.Current!.Clipboard.SetText(SelectedFileEntry?.Path ?? _fileCurrentPath);
        SetStatus(result.IsSuccess ? "Copied database path." : result.Error.Message);
        return Task.CompletedTask;
    }

    private async Task OpenSelectedFileSystemEntryAsync()
    {
        if (_selectedFileSystemPath is null || SelectedFileNode is not { } node ||
            !_fileEntries.TryGetValue(node, out var entry))
        {
            RestoreFileStatus();
            return;
        }
        if (entry.IsDirectory)
        {
            await NavigateFileSystemAsync(entry.Path, remember: true);
            return;
        }
        _fileHistory.Push(new(_fileCurrentPath, _selectedFileSystemPath, _linkedFiles));
        _filePath.Text = entry.Path;
        await SelectFileSystemEntryAsync(entry);
    }

    private async Task BackFileSystemAsync()
    {
        if (!_fileHistory.TryPop(out var previous))
        {
            RestoreFileStatus();
            return;
        }
        await NavigateFileSystemAsync(previous.Path, false, previous.SelectedPath, previous.Links);
        if (previous.Origin is { } origin)
        {
            ShowFileSource(previous.Source);
            if (await Navigate(origin.Query, origin.Id, origin.Field, false))
            {
                _origin = origin.Origin;
                _filter.Text = origin.Filter;
                ShowLocation();
                RestorePosition(origin);
            }
            _workspaceTabs.SelectedIndex = 0;
        }
    }

    private static string NormalizeLogicalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "/";
        var normalized = path.Replace('\\', '/').Trim();
        return normalized.StartsWith('/') ? normalized : "/" + normalized;
    }

    private async Task OpenFileSystemRootAsync()
    {
        ShowFileSource(null);
        _fileHistory.Clear();
        await NavigateFileSystemAsync("/", remember: false);
    }

    private void ShowFileMessage(string text)
    {
        ResetPreview();
        _filePreview.ShowLineNumbers = false;
        _filePreview.WordWrap = true;
        _filePreview.Text = text;
    }

    private sealed record FileLocation(string Path, string? SelectedPath, FileLinks? Links, Place? Origin = null,
        FileSource? Source = null);
    private sealed record FileSource(string Owner, string Path);

    private void RelocateFile(string source, string destination)
    {
        string Move(string path) => path == source || path.StartsWith(source + "/", StringComparison.Ordinal)
            ? destination + path[source.Length..] : path;
        FileSource? Relocate(FileSource? link) => link == null ? null : link with { Path = Move(link.Path) };
        ShowFileSource(Relocate(_sourceLink));
        var history = _fileHistory.ToArray();
        _fileHistory.Clear();
        foreach (var place in history.Reverse())
            _fileHistory.Push(place with
            {
                Path = Move(place.Path),
                SelectedPath = place.SelectedPath == null ? null : Move(place.SelectedPath),
                Source = Relocate(place.Source)
            });

        Target[] Moved(Target[] targets) => targets.Select(t => t with { Title = Move(t.Title) }).ToArray();
        foreach (var draft in _drafts.Values)
            foreach (var (field, links) in draft.Links)
                if (links.Relation.FileColumn != null)
                    draft.Links[field] = links with { Original = Moved(links.Original), Current = Moved(links.Current) };
    }
}
