using SoloUI;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow : Window
{
    private readonly BrowserSession _session;
    private readonly TreeView _collections = new() { Dock = Edges.Fill };
    private readonly Label _databaseLabel = Caption("Open a SoloDB or SQLite file to begin");
    private readonly Label _status = Caption("No database open");
    private readonly TabView _workspaceTabs;
    private readonly Button _closeDatabase;
    private readonly Button _openDatabase;
    private readonly Dictionary<string, TreeNode> _nodes = new(StringComparer.Ordinal);
    private bool _binding;
    private bool _opening;
    private Button _stopCallback = null!;
    private int _revision;

    internal BrowserWindow(Application application, BrowserSession session, WindowsUpdates? updates = null)
    {
        _session = session;
        Title = "SoloDB Browser";
        Name = "SoloDBBrowser";
        Size = new(1360, 840);
        MinimumSize = new(1000, 620);
        _workspaceTabs = new TabView
        {
            Dock = Edges.Fill,
            Enabled = false,
            Pages =
            [
                new TabPage { Text = "Documents", Icon = Lucide.Get("table"), Content = BuildCollectionPage() },
                new TabPage { Text = "Files", Icon = Lucide.Get("folder"), Content = BuildFileSystemPage() },
                new TabPage { Text = "SQL", Icon = Lucide.Get("terminal"), Content = BuildEditor(false) },
                new TabPage { Text = "TypeScript", Icon = Lucide.Get("braces"), Content = BuildEditor(true) },
                new TabPage { Text = "Triggers", Icon = Lucide.Get("bolt"), Content = BuildTriggers() },
                new TabPage { Text = "Drafts", Icon = Lucide.Get("file-pen"), Content = BuildDrafts() }
            ]
        };
        _soloPages = _workspaceTabs.Pages.ToArray();
        _sqlitePages =
        [
            new TabPage { Text = "Rows", Icon = Lucide.Get("table"), Content = BuildRows() },
            new TabPage { Text = "Schema", Icon = Lucide.Get("braces"), Content = _schema },
            _soloPages[2]
        ];
        _sidebar = new SplitView
        {
            Orientation = Orientation.Vertical,
            SplitterPosition = 272,
            First = new Panel { Padding = new(8), Controls = [_objectTitle, _collections] },
            Second = _soloIndexes = BuildIndexes()
        };
        _stopCallback = ActionButton("Stop callback", 120, () =>
        {
            _session.StopScript();
            return Task.CompletedTask;
        });
        _stopCallback.Visible = false;
        _collections.ToolTipText = "Choose a collection for Documents and indexes. SQL and TypeScript stay open.";
        _openDatabase = ActionButton("Open database…", 150, ChooseDatabase, style: ButtonStyle.Primary);
        _closeDatabase = ActionButton("Close database", 140, CloseDatabase);
        _closeDatabase.Visible = false;
        _databaseLabel.Margin = new(8, 0);
        _location.Font = new("JetBrains Mono", 15, 600);
        var navigation = Tool("Sidebar", "panel-left", "Hide or show the database sidebar.", () =>
        {
            _sidebar.Visible = !_sidebar.Visible;
            return Task.CompletedTask;
        }, Edges.Left);
        Controls =
        [
            Bar(navigation, ActionButton("About", 76, ShowAbout, Edges.Left), _stopCallback, _openDatabase,
                _closeDatabase, BuildPendingReview(), _databaseLabel),
            BuildStatusBar(application, updates),
            new SplitView { Dock = Edges.Fill, First = _sidebar, Second = _workspaceTabs, SplitterPosition = 222 }
        ];
        _collections.SelectionChanged += (_, _) =>
        {
            if (!_binding && _collections.FocusedNode is { } node)
            {
                if (_sqliteMode) _ = ShowTable(new(node.Text));
                else
                {
                    if (_workspaceTabs.SelectedIndex is not (2 or 3)) _workspaceTabs.SelectedIndex = 0;
                    _ = OpenCollection(node.Text);
                }
            }
            return default;
        };
        SetupHelp();
        ConfigureFileSystemEvents();
        _workspaceTabs.SelectedIndexChanged += (_, _) =>
        {
            if (_changingMode) return default;
            _sql.Language = _workspaceTabs.SelectedIndex == 2 ? new BrowserSession.SqlLanguage(_session) : null;
            if (_sqliteMode)
            {
                SetStatus(_workspaceTabs.SelectedIndex == 2 ? "SQL  Ctrl+Enter to run  Ctrl+Space for completion" : _tableTitle.Text);
                return default;
            }
            if (_workspaceTabs.SelectedIndex == 0)
                SetStatus(_page == null ? "Select a collection to browse documents." : _document.Text);
            if (_workspaceTabs.SelectedIndex == 1)
                UpdateFileActions();
            if (_workspaceTabs.SelectedIndex == 2)
                SetStatus("Raw SQL  Ctrl+Enter to run  Ctrl+Space for completion");
            if (_workspaceTabs.SelectedIndex == 3)
            {
                SetStatus("TypeScript  Ctrl+Space for completion  Ctrl or ⌘ + Enter to run");
                _typescript.Language = _session;
                if (_outputTabs.SelectedIndex == 3) _ = ShowDeclarations();
            }
            else _typescript.Language = null;
            if (_workspaceTabs.SelectedIndex == 4)
            {
                SetStatus("Handlers stay active until removed, the file closes or SoloDB Browser exits.");
                _ = RefreshTriggers();
            }
            if (_workspaceTabs.SelectedIndex == 5) ShowDrafts();
            return default;
        };
        _session.OutputAvailable = () => application.Dispatcher.Post(DrainOutput);
        Closing += async (_, args) =>
        {
            args.Cancel = true;
            if (_opening || _saving)
            {
                SetStatus("The current database operation must finish before SoloDB Browser can close.");
                return;
            }
            if (!await ConfirmExitWork()) return;
            args.Cancel = false;
            _previewRequest++;
            ResetPreview();
            _results?.Dispose();
            _session.OutputAvailable = null;
            _updateChecks?.Cancel();
            _revision++;
        };
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        Trimming = SoloUI.Text.TextTrimming.CharacterEllipsis,
        Dock = Edges.Fill,
        VerticalTextAlignment = Alignment.Center,
        Font = new("JetBrains Mono", 13)
    };

    private static Label Heading(string text) => new()
    {
        Text = text,
        Trimming = SoloUI.Text.TextTrimming.CharacterEllipsis,
        Font = new("JetBrains Mono", 12, 600),
        Dock = Edges.Top,
        Size = new(0, 28),
        VerticalTextAlignment = Alignment.Center
    };

    private static string CountLabel(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";

    private static Panel Bar(params Control[] controls) => new()
    {
        Dock = Edges.Top,
        Size = new(0, 40),
        Padding = new(6, 5),
        Controls = [.. controls]
    };

    private Button ActionButton(string text, int width, Func<Task> action, Edges dock = Edges.Right,
        ButtonStyle style = ButtonStyle.Secondary)
    {
        var button = new Button
        {
            Style = style,
            Text = text,
            Size = new(width, 30),
            Dock = dock,
            Margin = new(2, 0),
            ToolTipText = Explain(text)
        };
        button.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(error.Message); }
        };
        return button;
    }

    private void SetStatus(string message) => _status.ToolTipText = _status.Text = message.ReplaceLineEndings(" ");

    private async Task ChooseDatabase()
    {
        if (_opening || _saving || _running) return;
        var chosen = await OpenFileDialog.ShowAsync(this, new OpenFileOptions
        {
            Title = "Open SoloDB or SQLite database",
            Filters = [new FileDialogFilter("Database files", "*.solodb", "*.sdb", "*.db", "*.sqlite", "*.sqlite3"),
                new FileDialogFilter("All files", "*")]
        });
        if (chosen.IsSuccess && !string.IsNullOrWhiteSpace(chosen.Value)) await OpenDatabaseAsync(chosen.Value);
    }

    internal async Task OpenDatabaseAsync(string path)
    {
        if (_opening || _saving || _running) return;
        if (!File.Exists(path)) { SetStatus($"File does not exist: {path}"); return; }
        if (PendingCount != 0)
        {
            _workspaceTabs.SelectedIndex = 5;
            SetStatus("Commit or discard pending changes before switching files.");
            return;
        }
        _sql.Language = _typescript.Language = null;
        _opening = true;
        _revision++;
        _workspaceTabs.Enabled = _collections.Enabled = false;
        try
        {
            SetStatus($"Opening {path}…");
            var names = await _session.Open(path);
            SetDatabaseMode(_session.IsSQLite);
            Title = "SoloDB Browser — " + Path.GetFileName(path);
            SwitchEditors(Path.GetFullPath(path), names.Count == 0 ? null : names[0]);
            _closeDatabase.Visible = true;
            _databaseLabel.Text = (_sqliteMode ? "SQLite   " : "SoloDB   ") + Path.GetFileName(_currentFile);
            _databaseLabel.ToolTipText = _currentFile;
            _history.Clear();
            _workspaceTabs.SelectedIndex = 0;
            _filePreview.Text = _types.Text = "";
            _grid.ResetWidths();
            _fields.ResetWidths();
            _sqlGrid.ResetWidths();
            _triggers.ResetWidths();
            _targets.ResetWidths();
            _pending.ResetWidths();
            _diagnostics.ResetWidths();
            ClearPage();
            BindNames(names);
            if (_sqliteMode)
            {
                if (names.Count > 0) await ShowTable(new(names[0]));
                else ShowEmptySQLite();
                return;
            }
            await OpenFileSystemRootAsync();
            await RefreshTriggers();
            if (names.Count != 0) await Navigate(new(names[0]), remember: false);
            else SetStatus("No collections. Use db.GetCollection in TypeScript to create one.");
        }
        catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(error.Message); }
        finally
        {
            if (_currentFile != null && _workspaceTabs.SelectedIndex == 2) _sql.Language = new BrowserSession.SqlLanguage(_session);
            if (_currentFile != null && _workspaceTabs.SelectedIndex == 3) _typescript.Language = _session;
            _opening = false;
            _workspaceTabs.Enabled = _collections.Enabled = _currentFile != null;
        }
    }

    private void BindNames(IReadOnlyList<string> names)
    {
        _binding = true;
        try
        {
            foreach (var node in _nodes.Values) _collections.Nodes.Remove(node);
            _nodes.Clear();
            foreach (var name in names)
            {
                var node = new TreeNode(name) { Icon = Lucide.Get("table") };
                _nodes.Add(name, node);
                _collections.Nodes.Add(node);
            }
        }
        finally { _binding = false; }
    }

    private void Activate(ItemView view, Func<Task> action)
    {
        view.ItemActivated += async (_, _) =>
        {
            try { await action(); }
            catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(error.Message); }
        };
    }

    private static void OnEnter(Control field, Func<Task> action)
    {
        field.KeyDown += async (_, key) =>
        {
            if (key.Key != Key.Enter) return;
            key.Handled = true;
            await action();
        };
    }
}
