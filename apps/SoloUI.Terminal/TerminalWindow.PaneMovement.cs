using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private sealed record PaneMove(Control Content, TabPage Owner, TabPage? Header, SplitView Split,
        Control Remaining, Action<Control?> Replace);

    private PaneMove? ReadPaneMove(Control source)
    {
        if (_closing || IsModalBlocked) return null;
        var split = source as TerminalDockSplit ?? PaneSplit(source);
        if (split is TerminalDockSplit dock && dock.Docked == source) source = dock;
        var moving = source is TerminalDockSplit group ? group.Docked : source;
        if (split is null || moving is null) return null;
        var remaining = split.First == moving ? split.Second : split.Second == moving ? split.First : null;
        var first = Panes(moving).FirstOrDefault();
        if (remaining is null || first is null ||
            OwningTitlePage(first) is not { Content: { } root } owner || !IsTerminalPage(owner) ||
            FindSlot(root, split, child => owner.Content = child) is not { } replace) return null;
        return new(moving, owner, source is TerminalDockSplit original ? original.Header : null,
            split, remaining, replace);
    }

    private static SplitView? PaneSplit(Control source)
    {
        for (Control? current = source.Parent; current is not null; current = current.Parent)
            if (current is SplitView split && (split.First == source || split.Second == source)) return split;
        return null;
    }

    internal bool CanMovePane(TerminalView pane) => !_closing && !IsModalBlocked && PaneSplit(pane) is not null &&
        OwningTitlePage(pane) is { } owner && IsTerminalPage(owner);

    internal static string PaneMoveLabel(TerminalView pane) =>
        pane.SessionTitle ?? pane.LaunchTitle ?? "Terminal";

    internal void QueueMoveToTab(Control source)
    {
        if (ReadPaneMove(source) is not { Owner: var owner }) return;
        Application.Dispatcher.Post(() =>
        {
            if (ReadPaneMove(source)?.Owner == owner) MoveToTab(source, _tabs.Pages.IndexOf(owner) + 1);
        });
    }

    private TabPage ExtractPaneMove(PaneMove move)
    {
        var header = move.Header ?? NewTabHeader(Panes(move.Content).First(), null, default);
        if (move.Split is TerminalDockSplit dock && move.Header == dock.Header) _ = dock.ReleaseHeader();
        move.Split.First = move.Split.Second = null;
        move.Replace(null);
        if (move.Split.Visible && !Panes(move.Remaining).Any(pane => pane.Visible)) ShowAll(move.Remaining);
        move.Remaining.Visible = move.Split.Visible;
        move.Replace(move.Remaining);
        move.Split.Dispose();
        if (move.Owner.Content is { } remainingRoot) ShowAll(remainingRoot);
        move.Content.Visible = true;
        return header;
    }

    internal bool MoveToTab(Control source, int index)
    {
        if (index < 0 || index > _tabs.Pages.Count || ReadPaneMove(source) is not { } move) return false;
        var edge = move.Split is TerminalDockSplit dock ? dock.EdgeName :
            move.Split.Orientation == Orientation.Horizontal ? "right" : "bottom";
        if (FocusedPane(FocusedControl) is { } focus && VisibleWithin(focus, move.Content) &&
            move.Header is { } old && _titles.TryGetValue(old, out var title)) title.Active = focus;
        HideSearch(restoreFocus: false);
        var header = ExtractPaneMove(move);
        header.Content = move.Content;
        _tabs.Pages.Insert(index, header);
        RefreshPageTitle(move.Owner);
        RefreshPageTitle(header, added: true);
        _tabs.Select(header);
        FocusSelected();
        RequestSessionCheckpoint();
        TabDockingChanged?.Invoke(new("returned", ReadTabId(header), ReadTabId(move.Owner), edge, null, index));
        return true;
    }

    internal bool MovePaneBeside(Control source, TerminalView target, TerminalDockEdge edge)
    {
        if (!Enum.IsDefined(edge) || ReadPaneMove(source) is not { } move ||
            OwningTitlePage(target) is not { Content: { } root } destination || !IsTerminalPage(destination) ||
            !VisibleWithin(target, root) || VisibleWithin(target, move.Content)) return false;
        var slot = target == move.Remaining ? move.Replace : FindSlot(root, target, child => destination.Content = child);
        if (slot is null || ProjectDockTarget(move.Content, target, edge, MoveTargetBounds(move, target)) is null) return false;
        var focus = FocusedPane(FocusedControl);
        HideSearch(restoreFocus: false);
        var header = ExtractPaneMove(move);
        if (move.Owner != destination) RefreshPageTitle(move.Owner);
        PlaceDockedTab(header, move.Content, destination, target, edge, slot, "moved");
        Application.Dispatcher.Post(() => FocusPane(focus is not null && VisibleWithin(focus, move.Content)
            ? focus : Panes(move.Content).FirstOrDefault(pane => pane.Visible)));
        return true;
    }

    private static RectangleF MoveTargetBounds(PaneMove move, TerminalView target) =>
        VisibleWithin(target, move.Remaining) ? ProjectPaneBounds(move.Remaining, target, WindowBox(move.Split)) : WindowBox(target);

    internal void PreviewPaneMove(Control source, PointF point)
    {
        if (ReadPaneMove(source)?.Owner == _tabs.SelectedPage && _tabs.TryHeaderInsertion(point, out _, out var marker, out var area))
            ShowDockPreview(area, split: false, marker);
        else if (FindPaneMoveTarget(source, point) is { } target) ShowDockPreview(target.Preview, split: true);
        else ClearDockPreview();
    }

    internal void DropPaneMove(Control source, PointF point)
    {
        if (ReadPaneMove(source)?.Owner == _tabs.SelectedPage && _tabs.TryHeaderInsertion(point, out var index, out _, out _))
        {
            var before = index < _tabs.Pages.Count ? _tabs.Pages[index] : null;
            Application.Dispatcher.Post(() =>
            {
                if (before is null || before.Parent == _tabs)
                    MoveToTab(source, before is null ? _tabs.Pages.Count : _tabs.Pages.IndexOf(before));
            });
        }
        else if (FindPaneMoveTarget(source, point) is { } target)
            Application.Dispatcher.Post(() =>
            {
                if (FindPaneMoveTarget(source, point) is { } current && current.Pane == target.Pane && current.Edge == target.Edge)
                    MovePaneBeside(source, target.Pane, target.Edge);
            });
    }

    private DockTarget? FindPaneMoveTarget(Control source, PointF point)
    {
        if (ReadPaneMove(source) is not { } move || move.Owner != _tabs.SelectedPage ||
            move.Owner.Content is not { } root || PaneAtDockPoint(root, point) is not { } target ||
            VisibleWithin(target, move.Content) || NearestEdge(WindowBox(target), point) is not { } edge) return null;
        return ProjectDockTarget(move.Content, target, edge, MoveTargetBounds(move, target));
    }
}
