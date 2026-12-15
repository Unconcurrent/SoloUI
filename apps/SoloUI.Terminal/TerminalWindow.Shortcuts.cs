using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Terminal.Configuration;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private TerminalActions _windowActions;
    private readonly Dictionary<TerminalAction, MenuItem> _shortcutMenuItems = [];
    private SplitButton? _newTabButton;

    private bool DispatchShortcut(TerminalView? pane, KeyEventArgs key, ShortcutFocus focus)
    {
        try { return ResolveShortcut(pane, key, focus); }
        catch (Exception failure) when (TerminalFaults.Current is { } faults)
        {
            faults.Refuse(failure, "shortcut", pane);
            return true;
        }
    }

    private bool ResolveShortcut(TerminalView? pane, KeyEventArgs key, ShortcutFocus focus)
    {
        var actions = pane?.CurrentActions ?? _windowActions;
        if (actions.Resolve(new(key.Key, key.Modifiers)) is not { CommandId: { } id }) return false;
        if (TerminalShortcutCatalog.BuiltIn(id) is { } action)
        {
            if (!TerminalShortcutCatalog.InScope(action, focus)) return false;
            TerminalFaults.Command(pane, action, (Window: this, Key: key),
                static (view, command, context) => context.Window.RunCommand(view, context.Key, command));
            return true;
        }
        if (pane is null || focus != ShortcutFocus.Terminal || !ExtensionRuntime.IsSupported) return false;
        return TerminalExtensions.For(Application).TryInvokeShortcut(id, pane, key.IsRepeat);
    }

    private string? EditableProfilePath(TerminalView? pane) =>
        (pane is { UserConfigPath: not null } ? pane.ConfigPath : pane?.ConfigPath ?? _configPath) switch
        {
            "NONE" => null,
            { } explicitPath => explicitPath,
            _ => pane?.UserConfigPath ?? _userConfigPath,
        };

    private void RefreshShortcutHints()
    {
        var pane = SettingsPane();
        var actions = pane?.CurrentActions ?? _windowActions;
        foreach (var (action, menuItem) in _shortcutMenuItems) menuItem.Shortcut = actions.Hint(action);
        if (_newTabButton is { } button)
            button.ToolTipText = actions.Hint(TerminalAction.NewTab) is { } shortcut ? $"New tab ({shortcut})" : "New tab";
        pane?.FindOverlay?.RefreshShortcutHints();
    }

    private void RefreshEditableProfiles()
    {
        HashSet<string> paths = new(TerminalExtensions.PackagePaths);
        if (EditableProfilePath(null) is { } windowPath) paths.Add(windowPath);
        foreach (var page in OwnedTabs)
        {
            if (page.Content is not { } content) continue;
            foreach (var pane in Panes(content))
                if (EditableProfilePath(pane) is { } panePath) paths.Add(panePath);
        }
        foreach (var path in paths)
        {
            try { ApplyProfileEdits(path, TerminalSettingsFile.Load(path).ReadProfile()); }
            catch (Exception failure) when (TerminalSettingsEditor.IsFileError(failure))
            {
                // Keep the last accepted settings while an unavailable profile is being repaired.
            }
        }
    }

    private void PublishProfileEdits(string path, TerminalProfile profile)
    {
        foreach (var host in Application.Hosts)
            if (host.Window is TerminalWindow window) window.ApplyProfileEdits(path, profile);
    }

    private void ApplyProfileEdits(string path, TerminalProfile profile)
    {
        if (TerminalExtensions.PackagePaths.Equals(EditableProfilePath(null), path)) _windowActions = profile.Actions;
        foreach (var page in OwnedTabs)
        {
            if (page.Content is not { } content) continue;
            bool changed = false;
            foreach (var pane in Panes(content))
            {
                if (!TerminalExtensions.PackagePaths.Equals(EditableProfilePath(pane), path)) continue;
                pane.CurrentActions = profile.Actions;
                pane.CurrentTabNames = profile.TabNames;
                pane.FindOverlay?.RefreshShortcutHints();
                changed = true;
            }
            if (changed) RefreshPageTitle(page);
        }
        RefreshShortcutHints();
    }
}
