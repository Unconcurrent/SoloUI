using SoloUI;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly CodeTextBox _sql = new()
    {
        Name = "SQL editor",
        Dock = Edges.Fill,
        WordWrap = false,
        ShowLineNumbers = true,
        Font = new("JetBrains Mono", 14)
    };
    private readonly CodeTextBox _typescript = new()
    {
        Name = "TypeScript editor",
        Dock = Edges.Fill,
        WordWrap = false,
        ShowLineNumbers = true,
        Font = new("JetBrains Mono", 14)
    };
    private readonly TextArea _insight = new()
    {
        ReadOnly = true,
        Dock = Edges.Fill,
        WordWrap = false,
        Font = new("JetBrains Mono", 13),
        Padding = new(6, 3)
    };
    private readonly BrowserTable _diagnostics = new() { FillColumn = 2, Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private TabView _outputTabs = null!;
    private readonly TabPage _problems = new() { Text = "Problems" };
    private IReadOnlyList<CodeDiagnostic> _issues = [];
    private Button _toggleOutput = null!;
    private readonly TextArea _console = Area(true);
    private readonly TextArea _types = Area(true);
    private Button _sqlStop = null!;
    private Button _stop = null!;
    private bool _running;
    private CancellationTokenSource? _execution;
    private readonly TextArea _source = Area(true);
    private readonly BrowserTable _triggers = new() { Font = new("JetBrains Mono", 13), Dock = Edges.Fill };
    private IReadOnlyList<TriggerSnapshot> _installed = [];

    private static TextArea Area(bool readOnly) => new()
    {
        Dock = Edges.Fill,
        ReadOnly = readOnly,
        WordWrap = false,
        ShowLineNumbers = !readOnly,
        Font = new("JetBrains Mono", 14)
    };

    private Panel BuildEditor(bool script)
    {
        var editor = script ? _typescript : _sql;
        editor.KeyDown += (_, key) =>
        {
            if (key.Key == Key.Enter && (key.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
            {
                key.Handled = true;
                // Finish routing this key now so Stop can receive the next gesture.
                _ = Run(script);
            }
            return default;
        };
        var run = ActionButton("Run", 80, () => Run(script), style: ButtonStyle.Primary);
        var stop = ActionButton("Stop", 62, () => { _execution?.Cancel(); return Task.CompletedTask; });
        stop.Enabled = false;
        if (script) _stop = stop;
        else _sqlStop = stop;
        var toggle = ActionButton("Hide output", 112, () =>
        {
            ToggleResults(script);
            return Task.CompletedTask;
        });
        if (script) _toggleOutput = toggle;
        else _sqlToggle = toggle;
        var watch = ActionButton("Watch edits", 112, WatchEdits);
        watch.Visible = script;
        var bar = Bar(run, stop, toggle, watch, ActionButton("Autocomplete", 124, () =>
            {
                editor.Focus();
                editor.RequestCompletion();
                return Task.CompletedTask;
            }),
            Tool("Open…", "folder-open", "Load a source file into this editor.", () => LoadEditor(script), Edges.Left),
            Tool("Save as…", "save", "Save the complete editor text to a file.", () => SaveEditor(script), Edges.Left),
            Caption("Ctrl+Enter"));
        var details = script ? BuildOutput() : _sqlOutput = BuildResults();
        var editorPane = new Panel { Dock = Edges.Fill };
        if (script)
        {
            var context = Bar(_insight);
            _insight.ToolTipText = "F8 or Shift+F8 selects the next or previous problem. Ctrl+Space opens suggestions.";
            context.Dock = Edges.Bottom;
            editorPane.Controls.Add(context);
        }
        else editorPane.Controls.Add(SqlTools());
        editorPane.Controls.Add(editor);
        return new Panel
        {
            Controls = [bar, new SplitView
            {
                Dock = Edges.Fill, Orientation = Orientation.Vertical, FixedPane = FixedPane.None, SplitterPosition = script ? 480 : 316,
                First = new Panel { MinimumSize = new(0, 140), Padding = new(6, 0), Controls = [editorPane] }, Second = details
            }]
        };
    }

    private async Task ShowDeclarations()
    {
        var file = _currentFile;
        string text;
        try { text = await _session.Declarations(); }
        catch (Exception error) when (BrowserSession.IsUserError(error)) { text = error.Message; }
        if (!_opening && file == _currentFile) _types.Text = text;
    }

    private Control _sqlOutput = null!;
    private Button _sqlToggle = null!;

    private void ToggleResults(bool script)
    {
        var pane = script ? _outputTabs : _sqlOutput;
        pane.Visible = !pane.Visible;
        (script ? _toggleOutput : _sqlToggle).Text = pane.Visible ? "Hide output" : "Show output";
    }

    private TabView BuildOutput()
    {
        _console.WordWrap = true;
        _values.Expanding += ExpandResult;
        _values.ToolTipText = "Expand a row to inspect typed values. Raw text contains the console output for copying.";
        _problems.Content = _diagnostics;
        _outputTabs = new TabView
        {
            MinimumSize = new(0, 148),
            Pages =
            [
                new TabPage { Text = "Console", Content = OutputPane(false) },
                new TabPage { Text = "Raw text", Content = OutputPane(true) },
                _problems,
                new TabPage { Text = "Type declarations", Content = _types }
            ]
        };
        _outputTabs.SelectedIndexChanged += async (_, _) =>
        {
            if (_outputTabs.SelectedIndex == 3) await ShowDeclarations();
        };
        _typescript.AnalysisChanged += (_, _) => { ShowAnalysis(); return default; };
        _diagnostics.SelectionChanged += (_, _) =>
        {
            if ((uint)_diagnostics.FocusedIndex < _issues.Count) _typescript.GoToDiagnostic(_issues[_diagnostics.FocusedIndex]);
            return default;
        };
        return _outputTabs;
    }

    private void ShowAnalysis()
    {
        var result = _typescript.Analysis;
        if (result == null)
        {
            if (_typescript.Language == null)
            {
                _issues = [];
                _diagnostics.Items = null;
                _problems.Text = "Problems";
                _insight.Text = "";
            }
            return;
        }
        var caret = _typescript.CaretOffset;
        var local = result.Diagnostics.FirstOrDefault(d => d.Length > 0 && caret >= d.Start && caret <= d.Start + d.Length);
        string? hint = local?.Message ?? result.Signature ?? result.Symbol;
        _insight.Text = (hint ?? "Ctrl+Space   Complete     F8   Next problem     Ctrl+Enter   Run").ReplaceLineEndings(" ");
        int start = _insight.Text.IndexOf('[', StringComparison.Ordinal);
        int end = _insight.Text.LastIndexOf(']');
        if (local == null && result.Signature != null && start >= 0 && end > start)
            _insight.SetColoredRanges([new(start, end - start + 1, new("JetBrains Mono", 13, 700), EffectiveTheme.Primary)]);
        else _insight.SetColoredRanges([]);
        if (_issues.SequenceEqual(result.Diagnostics)) return;
        _issues = result.Diagnostics;
        _problems.Text = $"Problems ({_issues.Count})";
        var text = _typescript.Text;
        var messages = _issues.Select(d =>
        {
            var prefix = text.AsSpan(0, d.Start);
            return (Location: $"{1 + prefix.Count('\n')}:{d.Start - prefix.LastIndexOf('\n')}", Issue: d);
        }).ToArray();
        _diagnostics.Bind(new Cells(messages.Length, (row, col) => col switch
        {
            0 => messages[row].Issue.IsWarning ? "Warning" : "Error",
            1 => messages[row].Location,
            _ => messages[row].Issue.Message.ReplaceLineEndings(" ")
        }), [Column("Problem", 88), Column("Line", 80), Column("Message", 240)]);
    }

    private static string AppendLine(string source) =>
        source.Length == 0 || source.EndsWith('\n') ? source : source + (source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");

    private Task WatchEdits()
    {
        if (_page == null) { SetStatus("Choose a collection first."); return Task.CompletedTask; }
        string name = _page.Query.Name;
        _typescript.Text = AppendLine(_typescript.Text) + $"db.GetCollection({JsonOutput.Quote(name)}).OnUpdated(ctx => " +
            "console.log(ctx.CollectionName, ctx.OldItem, ctx.Item));";
        return Task.CompletedTask;
    }

    private bool _runningScript;

    private async Task Run(bool script)
    {
        if (_running || _opening || _saving) return;
        _runningScript = script;
        _running = true;
        if (!(script ? _outputTabs.Visible : _sqlOutput.Visible)) ToggleResults(script);
        if (script)
        {
            _outputTabs.SelectedIndex = 0;
            Message($"Run {++_run}  {DateTime.Now:HH:mm:ss}");
        }
        _stop.Enabled = script;
        _sqlStop.Enabled = !script;
        SetStatus(script ? "Checking TypeScript and running…" : "Executing SQL…");
        using var running = _execution = new CancellationTokenSource();
        try { await ExecuteEditor(script, running.Token); }
        finally
        {
            _execution = null;
            _running = _stop.Enabled = _sqlStop.Enabled = false;
        }
    }

    private async Task ExecuteEditor(bool script, CancellationToken token)
    {
        int revision = _revision;
        string result;
        try
        {
            if (script)
            {
                await _session.RunTypeScript(_typescript.Text, token);
                result = "TypeScript finished";
            }
            else
            {
                var sql = await _session.ExecuteSql(_sql.Text, _parameters.Text, token);
                SetResults(sql);
                result = sql.RecordsAffected < 0 ? "SQL finished" : $"SQL affected {sql.RecordsAffected} rows";
            }
        }
        catch (OperationCanceledException)
        {
            result = script ? "TypeScript interrupted" : "SQL interrupted";
            if (script) Message(result);
            else SetResults(null, result);
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (script)
            {
                if (error is QuickJS.Aot.TypeScript.TypeScriptCompilationException failure)
                    Message(string.Join("\n", failure.Diagnostics.Select(d => $"{d.Line}:{d.Column}   {d.Message}")));
                else Message(error.Message);
            }
            else SetResults(null, error.Message);
            result = error is QuickJS.Aot.TypeScript.TypeScriptCompilationException ? "TypeScript errors  F8 to navigate" : error.Message;
        }
        _stop.Enabled = _sqlStop.Enabled = false;
        try
        {
            if (_sqliteMode)
            {
                _sql.RefreshLanguage();
                await RefreshTables();
                SetStatus(result);
                return;
            }
            await RefreshImports();
            _typescript.RefreshLanguage();
            _sql.RefreshLanguage();
            var names = await _session.ListCollections();
            if (!_nodes.Keys.SequenceEqual(names)) BindNames(names);
            // A newer sidebar navigation queued on this worker already reads the post-command state.
            bool navigating = revision != _revision && _collections.FocusedNode is { } chosen && names.Contains(chosen.Text);
            if (!navigating && _page != null && names.Contains(_page.Query.Name))
            {
                var request = _page.Query;
                int refresh = _revision + 1;
                if (!await Navigate(request, _row?.Id, Field, false) && _revision == refresh)
                {
                    result += "  Could not refresh the current results. " + _status.Text;
                    await Navigate(new(request.Name), remember: false);
                }
            }
            else if (!navigating)
            {
                ClearPage();
                if (names.Count > 0) await Navigate(new(names[0]), remember: false);
            }
            await RefreshTriggers();
            if (_outputTabs.SelectedIndex == 3 && _workspaceTabs.SelectedIndex == 3) await ShowDeclarations();
            SetStatus(result);
        }
        catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(result + "  " + error.Message); }
    }

    private Panel BuildTriggers()
    {
        _triggers.SelectionChanged += (_, _) =>
        {
            if ((uint)_triggers.FocusedIndex < _installed.Count) _source.Text = _installed[_triggers.FocusedIndex].Source;
            return default;
        };
        return new Panel
        {
            Controls = [Bar(ActionButton("Remove", 90, RemoveTrigger), Caption("Handlers active on this database")),
                new SplitView { First = _triggers, Second = _source, SplitterPosition = 330, Dock = Edges.Fill }]
        };
    }

    private async Task RefreshTriggers()
    {
        long? current = (uint)_triggers.FocusedIndex < _installed.Count ? _installed[_triggers.FocusedIndex].Id : null;
        _installed = await _session.ListTriggers();
        _triggers.Bind(new Cells(_installed.Count, (r, c) => c == 0 ? _installed[r].Collection : _installed[r].Event),
            [Column("Collection", 156), Column("Event", 158)]);
        if (_installed.Count > 0)
        {
            int index = 0;
            while (index < _installed.Count && _installed[index].Id != current) index++;
            _triggers.Select(index == _installed.Count ? 0 : index);
            _source.Text = _installed[_triggers.FocusedIndex].Source;
        }
        else _source.Text = "Select a collection, then use Watch edits in TypeScript to add a handler and run it.";
    }

    private async Task RemoveTrigger()
    {
        if ((uint)_triggers.FocusedIndex >= _installed.Count) return;
        await _session.RemoveTrigger(_installed[_triggers.FocusedIndex].Id);
        await RefreshTriggers();
    }
}
