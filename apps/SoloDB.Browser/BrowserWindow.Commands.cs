using SoloUI;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    internal MenuBar Commands { get; }

    private readonly List<Action> _commandStates = [];
    private bool Ready => !_opening && !_saving;
    private bool InEditor => Ready && _currentFile != null && _workspaceTabs.SelectedIndex is 2 or 3;
    private bool InScript => _workspaceTabs.SelectedIndex == 3;

    private void RefreshCommands()
    {
        foreach (var refresh in _commandStates) refresh();
    }

    private static MenuItem Group(string title, params Control[] items) =>
        new(title) { Submenu = new Menu { Controls = [.. items] } };

    private MenuItem Command(string title, Func<Task> execute, Func<bool>? enabled = null, Shortcut? shortcut = null)
    {
        var command = new MenuItem(title) { Shortcut = shortcut };
        if (enabled != null) _commandStates.Add(() => command.Enabled = enabled());
        command.Click += (_, _) =>
        {
            // Return input to the window immediately so a long query can still be stopped.
            if (enabled == null || enabled()) _ = ExecuteAction(execute);
            return default;
        };
        return command;
    }

    private async Task ExecuteAction(Func<Task> execute)
    {
        try { await execute(); }
        catch (Exception error) when (BrowserSession.IsUserError(error)) { SetStatus(error.Message); }
    }

    private Task ToggleSidebar()
    {
        _sidebar.Visible = !_sidebar.Visible;
        RefreshCommands();
        return Task.CompletedTask;
    }

    private MenuBar BuildCommands()
    {
        var file = Group("&File",
            Command("&Open database…", ChooseDatabase, () => Ready && !_running, new(Key.O, KeyModifiers.Primary)),
            Command("&Close database", CloseDatabase, () => Ready && !_running && _currentFile != null,
                new(Key.W, KeyModifiers.Primary)),
            new Separator(),
            Command("&Load query or script…", () => LoadEditor(InScript), () => InEditor && !_running),
            Command("&Save as…", () => SaveEditor(InScript), () => InEditor, new(Key.S, KeyModifiers.Primary)));
        if (!OperatingSystem.IsMacOS())
        {
            file.Submenu!.Controls.Add(new Separator());
            file.Submenu.Controls.Add(Command("E&xit", async () => { await CloseAsync(); }));
        }

        var sidebar = Command("Show side&bar", ToggleSidebar);
        _commandStates.Add(() => sidebar.Checked = _sidebar.Visible);
        var view = Group("&View", sidebar, new Separator());
        for (int index = 0; index < _soloPages.Length; index++)
        {
            int page = index;
            var item = Command(_soloPages[page].Text, () =>
            {
                _workspaceTabs.SelectedIndex = page;
                if (page == 2) _sql.Focus();
                if (page == 3) _typescript.Focus();
                return Task.CompletedTask;
            }, () => Ready && _currentFile != null && page < _workspaceTabs.Pages.Count);
            _commandStates.Add(() =>
            {
                item.Visible = page < _workspaceTabs.Pages.Count;
                if (item.Visible) item.Text = _workspaceTabs.Pages[page].Text;
                item.Checked = _currentFile != null && _workspaceTabs.SelectedIndex == page;
            });
            view.Submenu!.Controls.Add(item);
        }

        var query = Group("&Query",
            Command("&Run", () => Run(InScript), () => InEditor && !_running, new(Key.Enter, KeyModifiers.Primary)),
            Command("&Stop", () => { _execution?.Cancel(); return Task.CompletedTask; }, () => _running),
            new Separator(),
            Command("&Autocomplete", () => Complete(InScript), () => InEditor),
            Command("Toggle &output", () => { ToggleResults(InScript); return Task.CompletedTask; }, () => InEditor));
        var bar = new MenuBar { Controls = [file, view, query, BuildHelpMenu()] };
        RefreshCommands();
        return bar;
    }

    private Task Complete(bool script)
    {
        var editor = script ? _typescript : _sql;
        editor.Focus();
        editor.RequestCompletion();
        return Task.CompletedTask;
    }
}
