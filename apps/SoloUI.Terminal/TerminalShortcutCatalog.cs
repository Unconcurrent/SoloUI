using SoloUI.Input;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed record TerminalShortcutCommand(string Id, string Title, string Group, string Scope, bool Available = true);

internal static class TerminalShortcutCatalog
{
    private static readonly TerminalShortcutCommand[] _builtIns =
    [
        Window(TerminalAction.NewTab, "New tab", "Tabs and windows"),
        Window(TerminalAction.TabMenu, "Open tab menu", "Tabs and windows"),
        Window(TerminalAction.TabList, "Open tab list", "Tabs and windows"),
        Window(TerminalAction.RenameTab, "Rename tab", "Tabs and windows"),
        Window(TerminalAction.AutomaticTabName, "Use automatic tab name", "Tabs and windows"),
        Window(TerminalAction.CloseTab, "Close tab", "Tabs and windows"),
        Window(TerminalAction.NewWindow, "New window", "Tabs and windows"),
        Window(TerminalAction.CloseWindow, "Close window", "Tabs and windows"),
        Window(TerminalAction.NextTab, "Next tab", "Tabs and windows"),
        Window(TerminalAction.PreviousTab, "Previous tab", "Tabs and windows"),
        Window(TerminalAction.MoveTabLeft, "Move tab left", "Tabs and windows"),
        Window(TerminalAction.MoveTabRight, "Move tab right", "Tabs and windows"),
        Window(TerminalAction.Tab1, "Select tab 1", "Tabs and windows"),
        Window(TerminalAction.Tab2, "Select tab 2", "Tabs and windows"),
        Window(TerminalAction.Tab3, "Select tab 3", "Tabs and windows"),
        Window(TerminalAction.Tab4, "Select tab 4", "Tabs and windows"),
        Window(TerminalAction.Tab5, "Select tab 5", "Tabs and windows"),
        Window(TerminalAction.Tab6, "Select tab 6", "Tabs and windows"),
        Window(TerminalAction.Tab7, "Select tab 7", "Tabs and windows"),
        Window(TerminalAction.Tab8, "Select tab 8", "Tabs and windows"),
        Window(TerminalAction.LastTab, "Select last tab", "Tabs and windows"),
        Window(TerminalAction.FullScreen, "Toggle full screen", "Tabs and windows"),
        Window(TerminalAction.Settings, "Open Settings", "Tabs and windows"),
        Window(TerminalAction.CheckForUpdates, "Check for updates", "Tabs and windows"),
        Pane(TerminalAction.SplitRight, "Split right", "Panes"),
        Pane(TerminalAction.SplitDown, "Split down", "Panes"),
        Pane(TerminalAction.FocusLeft, "Focus pane to the left", "Panes"),
        Pane(TerminalAction.FocusRight, "Focus pane to the right", "Panes"),
        Pane(TerminalAction.FocusUp, "Focus pane above", "Panes"),
        Pane(TerminalAction.FocusDown, "Focus pane below", "Panes"),
        Pane(TerminalAction.ZoomSplit, "Toggle pane zoom", "Panes"),
        Pane(TerminalAction.MovePaneToTab, "Move to new tab", "Panes"),
        Pane(TerminalAction.ClosePane, "Close pane", "Panes"),
        Pane(TerminalAction.Copy, "Copy selection", "Text and search"),
        Pane(TerminalAction.Paste, "Paste", "Text and search"),
        Pane(TerminalAction.SelectText, "Select text with keyboard", "Text and search"),
        Find(TerminalAction.Search, "Find text"),
        Find(TerminalAction.FindNext, "Find next match"),
        Find(TerminalAction.FindPrevious, "Find previous match"),
        Pane(TerminalAction.ScrollPageUp, "Scroll one page up", "Scrollback"),
        Pane(TerminalAction.ScrollPageDown, "Scroll one page down", "Scrollback"),
        Pane(TerminalAction.ScrollTop, "Scroll to start", "Scrollback"),
        Pane(TerminalAction.ScrollBottom, "Scroll to end", "Scrollback"),
        Pane(TerminalAction.IncreaseFont, "Increase text size", "Appearance"),
        Pane(TerminalAction.DecreaseFont, "Decrease text size", "Appearance"),
        Pane(TerminalAction.ResetFont, "Reset text size", "Appearance"),
    ];

    private static readonly Dictionary<string, TerminalAction> _actions = Enum.GetValues<TerminalAction>()
        .ToDictionary(action => action.ToString(), StringComparer.Ordinal);

    internal static TerminalAction? BuiltIn(string? id) =>
        id is not null && _actions.TryGetValue(id, out var action) ? action : null;

    internal static bool InScope(TerminalAction action, ShortcutFocus focus) => focus switch
    {
        ShortcutFocus.Terminal => true,
        ShortcutFocus.Find => action is TerminalAction.Search or TerminalAction.FindNext or TerminalAction.FindPrevious
            or TerminalAction.CloseTab,
        _ => IsWindowCommand(action),
    };

    private static bool IsWindowCommand(TerminalAction action) =>
        action is TerminalAction.NewTab or TerminalAction.CloseTab or TerminalAction.NewWindow or TerminalAction.CloseWindow or
        TerminalAction.NextTab or TerminalAction.PreviousTab or TerminalAction.MoveTabLeft or TerminalAction.MoveTabRight or
        >= TerminalAction.Tab1 and <= TerminalAction.LastTab or TerminalAction.Settings or TerminalAction.FullScreen or
        TerminalAction.TabMenu or TerminalAction.TabList or TerminalAction.RenameTab or TerminalAction.AutomaticTabName or
        TerminalAction.CheckForUpdates;

    internal static IEnumerable<TerminalShortcutCommand> Commands(TerminalActions actions, TerminalExtensions extensions)
    {
        foreach (var command in _builtIns) yield return command;
        HashSet<string> known = new(StringComparer.Ordinal);
        foreach (var extension in extensions.Loaded)
        {
            foreach (var command in extension.Commands)
            {
                string id = ExtensionId(extension.Path, command.Id);
                if (known.Add(id)) yield return new(id, command.Title, Path.GetFileName(extension.Path), "Terminal");
            }
        }
        foreach (string id in actions.ConfiguredIds)
        {
            if (BuiltIn(id) is not null || !known.Add(id)) continue;
            int separator = id.LastIndexOf(':');
            yield return new(id, Uri.UnescapeDataString(id[(separator + 1)..]), "Unavailable extensions", "Terminal", false);
        }
    }

    internal static string ExtensionId(string path, string id) =>
        "extension:" + Uri.EscapeDataString(OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path) +
        ":" + Uri.EscapeDataString(id);

    internal static bool IsChordKey(Key key) => key != Key.None && key is not (>= Key.LeftShift and <= Key.RightMeta);

    private static TerminalShortcutCommand Window(TerminalAction action, string title, string group) =>
        new(action.ToString(), title, group, "Window");

    private static TerminalShortcutCommand Pane(TerminalAction action, string title, string group) =>
        new(action.ToString(), title, group, "Terminal");

    private static TerminalShortcutCommand Find(TerminalAction action, string title) =>
        new(action.ToString(), title, "Text and search", "Terminal and Find");
}
