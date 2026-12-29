using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private void NewTab(TerminalView? source = null, TerminalLaunch? launch = null, TerminalSession? delegatedSession = null,
        TaskCompletionSource<string?>? startup = null, bool select = true)
    {
        var pane = NewPane(source, launch, delegatedSession, startup);
        AddTab(pane, launch?.Title, select: select);
    }

    private void AddTab(TerminalView pane, string? title, Control? root = null, Guid sessionId = default, bool select = true)
    {
        var page = NewTabHeader(pane, title, sessionId);
        page.Content = root ?? pane;
        _tabs.Pages.Add(page);
        RefreshPageTitle(page, added: true);
        if (select && !_restoringSession) { Select(_tabs.Pages.Count - 1); }
        RequestSessionCheckpoint();
    }

    private TabPage NewTabHeader(TerminalView pane, string? title, Guid sessionId)
    {
        var page = new TabPage
        {
            Text = title ?? pane.LaunchTitle ?? "Terminal",
            CanClose = true,
            Icon = pane.IsElevated ? _privilegeIcon : null,
        };
        _titles.Add(page, new(title, pane) { SessionId = sessionId == Guid.Empty ? Guid.NewGuid() : sessionId });
        return page;
    }

    private void CloseTab()
    {
        if (_tabs.SelectedPage is { } page)
        {
            int attachment = page.Attachment;
            var host = Host;
            Application.Dispatcher.Post(() => _tabs.RequestCloseAsync(page, attachment, host));
        }
    }

    private void CloseTab(TabPage page)
    {
        bool selected = page == _tabs.SelectedPage;
        if (_hiddenTabs.Remove(page, out var presentation))
        {
            presentation.Dispose();
            RefreshHiddenCount();
        }
        else if (!_tabs.Pages.Remove(page)) { return; }
        ReleaseTab(page);
        RefreshHeaderTitles();
        AfterTabClosed(selected);
    }

    internal void RetirePane(TerminalView pane)
    {
        if (pane.Parent is TerminalSlot slot && slot.Pane == pane)
        {
            DetachServicePane(pane);
            return;
        }
        var page = OwnedTabs.FirstOrDefault(page => page.Content is { } root && Panes(root).Contains(pane));
        if (page?.Content is not { } content) { return; }
        if (ReferenceEquals(content, pane))
        {
            CloseTab(page);
            return;
        }

        var previousFocus = FocusedControl;
        bool restoreFocus = FocusedPane(previousFocus) is not null || ReferenceEquals(_searchTarget, pane);
        var adjacent = RemoveFromSplit(content, pane, child => page.Content = child);
        if (adjacent is null) { return; }
        if (ReferenceEquals(_searchTarget, pane)) { HideSearch(restoreFocus: false); }
        if (!pane.ServiceOwnsLifetime)
        {
            RememberRetirement(StopRemovedPane(pane));
            pane.Dispose();
        }
        RefreshPageTitle(page);
        RequestSessionCheckpoint();

        if (restoreFocus && ReferenceEquals(page, _tabs.SelectedPage))
        {
            Application.Dispatcher.Post(() =>
            {
                if (ReferenceEquals(page, _tabs.SelectedPage) && ReferenceEquals(adjacent.Window, this))
                {
                    if (previousFocus is { Visible: true } && ReferenceEquals(previousFocus.Window, this) && previousFocus.Focus())
                    {
                        if (FocusedPane(previousFocus) is { } retained) { RecordPaneTitleFocus(retained); }
                        return;
                    }
                    FocusPane(Panes(adjacent).FirstOrDefault(candidate => candidate.Visible));
                }
            });
        }
    }

    private static Control? RemoveFromSplit(Control root, TerminalView pane, Action<Control?> replace)
    {
        if (root is not SplitView { First: { } first, Second: { } second } split) { return null; }
        if (ReferenceEquals(first, pane) || ReferenceEquals(second, pane))
        {
            var surviving = ReferenceEquals(first, pane) ? second : first;
            bool visible = split.Visible;
            split.First = null;
            split.Second = null;
            replace(null);
            if (visible && !Panes(surviving).Any(candidate => candidate.Visible)) { ShowAll(surviving); }
            surviving.Visible = visible;
            replace(surviving);
            split.Dispose();
            return surviving;
        }

        return RemoveFromSplit(first, pane, value => split.First = value) ??
            RemoveFromSplit(second, pane, value => split.Second = value);
    }

    private void ReleaseTab(TabPage page)
    {
        ReleaseExtensionTab(page);
        RememberRetirement(RetirePanes(page, removing: true));
        page.Dispose();
    }

    private void RememberRetirement(Task retirement)
    {
        _retiredTabs.RemoveAll(task => task.IsCompletedSuccessfully);
        _retiredTabs.Add(retirement);
    }

    private Task StopRemovedPane(TerminalView pane)
    {
        var stopped = pane.Stop();
        return _sessionGroup is { } group ? group.PruneAfterStopAsync(pane.SessionId, stopped) : stopped;
    }

    private Task RetirePanes(TabPage page, bool removing = false)
    {
        if (page.Content is not { } root) return Task.CompletedTask;
        var panes = Panes(root).ToArray();
        foreach (var pane in panes)
        {
            if (!pane.ServiceOwnsLifetime) continue;
            if (pane.Parent is TerminalSlot slot && slot.Pane == pane) slot.Release();
            else if (ReferenceEquals(page.Content, pane)) page.Content = null;
            else if (page.Content is { } remaining) _ = RemoveFromSplit(remaining, pane, value => page.Content = value);
        }
        return Task.WhenAll(panes.Where(pane => !pane.ServiceOwnsLifetime)
            .Select(pane => removing ? StopRemovedPane(pane) : pane.Stop()));
    }

    private void AfterTabClosed(bool focusSelected = true)
    {
        RequestSessionCheckpoint();
        if (_tabs.Pages.Count != 0 || _hiddenTabs.Count != 0)
        {
            if (focusSelected) FocusSelected();
            return;
        }

        Application.Dispatcher.Post(async () =>
        {
            if (_tabs.Pages.Count == 0 && _hiddenTabs.Count == 0) { await CloseAsync(); }
        });
    }
}
