using SoloUI.Controls;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private IEnumerable<TerminalDockSplit> DockedGroups()
    {
        foreach (var page in OwnedTabs)
        {
            if (page.Content is not { } content) continue;
            foreach (var group in DockedGroups(content)) yield return group;
        }
    }

    private static IEnumerable<TerminalDockSplit> DockedGroups(Control root)
    {
        if (root is not SplitView split) yield break;
        if (split is TerminalDockSplit { Header: not null } dock) yield return dock;
        if (split.First is { } before)
            foreach (var group in DockedGroups(before)) yield return group;
        if (split.Second is { } after)
            foreach (var group in DockedGroups(after)) yield return group;
    }

    internal TerminalDockSplit? FindDockedGroup(Guid id) =>
        DockedGroups().FirstOrDefault(group => group.Header is { } header && ReadTabId(header) == id);

    internal Guid ReadTabId(TabPage page) => _tabStates.GetOrCreateValue(page).Id;

    private ScriptDockedTab[] ReadDockedTabs(TerminalView? active)
    {
        var tabs = new List<ScriptDockedTab>();
        foreach (var split in DockedGroups())
        {
            if (split.Header is not { } header || split.Docked is not { } content || DockOwner(split) is not { } owner) continue;
            tabs.Add(new(ReadTabId(header), header.ToolTipText ?? header.Text, ReadTabId(owner), split.EdgeName,
                Panes(content).Select(pane => ReadPane(pane, active)).ToArray()));
        }
        return [.. tabs];
    }

    private ScriptPane ReadPane(TerminalView pane, TerminalView? active)
    {
        // Inventory reports shell state without testing a local or network path on the UI thread.
        string? directory = _reportedDirectories.TryGetValue(pane, out var report) ? report.Path
            : pane.ServiceOwnsLifetime ? pane.SavedDirectory : null;
        return new(pane.ScriptId, directory, pane == active, pane.HasRunningCommand, pane.IsElevated,
            pane.Transport is TerminalSession { CanAcceptInput: true });
    }
}
