using System.Runtime.CompilerServices;
using SoloUI.Controls;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private readonly Guid _scriptWindow = Guid.NewGuid();
    private readonly ConditionalWeakTable<TabPage, TabState> _tabStates = new();

    internal bool CanInspect => !_closing && !IsDisposingOrDisposed && Host is { IsRetiring: false };
    internal Guid ScriptWindowId => _scriptWindow;
    internal int TabCount => _tabs.Pages.Count;

    internal TerminalView StartServicePane(string name, TerminalCommand? command, string? directory, TaskCompletionSource<string?> startup)
    {
        var source = SettingsPane();
        var profile = (source?.Profile ?? _profile) with { WorkingDirectory = directory ?? InheritedDirectory(source) };
        var pane = NewPane(source, new TerminalLaunch(profile, null, name, command), startup: startup);
        pane.ServiceOwnsLifetime = true;
        AttachServicePane(name, pane);
        return pane;
    }

    internal void AttachServicePane(string name, TerminalView pane) => AddTab(pane, name);

    internal bool DetachServicePane(TerminalView pane, bool closeEmptyWindow = true)
    {
        if (pane.Parent is TerminalSlot slot && slot.Pane == pane)
        {
            bool refocus = InView(FocusedControl, slot);
            if (ReferenceEquals(_searchTarget, pane)) HideSearch(restoreFocus: false);
            slot.Release();
            if (refocus) FocusSelected();
            return true;
        }
        var page = OwnedTabs.FirstOrDefault(page => page.Content is { } root && Panes(root).Contains(pane));
        if (page is null) return false;
        if (ReferenceEquals(_searchTarget, pane)) HideSearch(restoreFocus: false);
        if (ReferenceEquals(page.Content, pane))
        {
            page.Content = null;
            if (closeEmptyWindow) CloseTab(page);
        }
        else
        {
            bool refocus = page == _tabs.SelectedPage && page.Content is { } content && InView(FocusedControl, content);
            _ = RemoveFromSplit(page.Content!, pane, child => page.Content = child);
            RefreshPageTitle(page);
            if (refocus) FocusSelected();
        }
        return true;
    }

    internal ScriptWindow ReadScriptState()
    {
        var active = FocusedPane(FocusedControl) ?? (_tabs.SelectedPage is not null ? SettingsPane() : null);
        var tabs = new ScriptTab[_tabs.Pages.Count + _hiddenTabs.Count];
        int index = 0;
        foreach (var page in OwnedTabs)
        {
            var panes = page.Content is { } root ? Panes(root).Select(pane => ReadPane(pane, active)).ToArray() : [];
            tabs[index++] = new(ReadTabId(page), page.Text, page == _tabs.SelectedPage, panes, IsTabHidden(page));
        }
        return new(_scriptWindow, Title, IsActive, tabs, ReadDockedTabs(active));
    }

    internal TerminalView? FindScriptPane(Guid id)
    {
        foreach (var page in OwnedTabs)
        {
            if (page.Content is not { } root) continue;
            foreach (var pane in Panes(root))
                if (pane.ScriptId == id && !pane.IsDisposingOrDisposed) return pane;
        }
        return null;
    }

    internal TabPage? FindScriptTab(Guid id)
    {
        foreach (var page in OwnedTabs)
            if (!page.IsDisposingOrDisposed && _tabStates.TryGetValue(page, out var known) && known.Id == id) return page;
        return FindDockedGroup(id)?.Header;
    }

    private sealed class TabState
    {
        internal readonly Guid Id = Guid.NewGuid();
        internal ExtensionView? Authored;
    }
}
