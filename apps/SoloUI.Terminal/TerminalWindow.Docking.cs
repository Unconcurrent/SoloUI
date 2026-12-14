using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Terminal.Extensions;

namespace SoloUI.Terminal;

internal enum TerminalDockEdge { Left, Right, Top, Bottom }

internal sealed partial class TerminalWindow : ITabHeaderDocking
{
    internal event Action<ScriptDockChange>? TabDockingChanged;

    private readonly TerminalDockChrome _dockChrome;
    private TabPage? _dockSource;
    private TabPage? _dockPrevious;
    private TabPage? _dockDestination;
    private DockPreview? _dockPreview;
    private bool _showedDestination;

    void ITabHeaderDocking.Begin(TabPage source, TabPage? previous)
    {
        if (!IsTerminalPage(source)) return;
        _dockSource = source;
        _dockPrevious = previous;
        _dockDestination = previous != source && IsTerminalPage(previous) ? previous :
            _tabs.Pages.Skip(_tabs.Pages.IndexOf(source) + 1).FirstOrDefault(IsTerminalPage) ??
            _tabs.Pages.FirstOrDefault(page => page != source && IsTerminalPage(page));
    }

    void ITabHeaderDocking.Preview(PointF position, TabPage? underHeader, bool inStrip)
    {
        if (_dockSource is not { } source || !IsTerminalPage(source)) return;
        if (inStrip)
        {
            if (underHeader != source && IsTerminalPage(underHeader)) _dockDestination = underHeader;
            if (_showedDestination)
            {
                _tabs.Select(source);
                _showedDestination = false;
                FocusSelected();
            }
            ClearDockPreview();
            return;
        }
        if (!WindowBox(_tabs).Contains(position) || !IsTerminalPage(_dockDestination) || _dockDestination == source)
        {
            ClearDockPreview();
            return;
        }

        if (_tabs.SelectedPage != _dockDestination)
        {
            _tabs.Select(_dockDestination);
            _showedDestination = true;
            if (Host is { } host) host.Frame.SettleCurrentLayout(host.Root);
        }
        if (TryDockTarget(position) is { } target) ShowDockPreview(target.Preview, split: true);
        else ClearDockPreview();
    }

    void ITabHeaderDocking.End(PointF? drop)
    {
        var source = _dockSource;
        var previous = _dockPrevious;
        bool previewed = _showedDestination;
        var target = drop is { } point && previewed ? TryDockTarget(point) : null;
        _dockSource = _dockPrevious = _dockDestination = null;
        _showedDestination = false;
        ClearDockPreview();
        if (source is null) return;
        if (target is { } accepted && DockTab(source, accepted.Pane, accepted.Edge)) return;
        if (previewed)
        {
            _tabs.Select(IsTerminalPage(previous) ? previous : source);
            FocusSelected();
        }
    }

    private DockTarget? TryDockTarget(PointF position)
    {
        if (_closing || IsModalBlocked || _tabs.SelectedPage != _dockDestination ||
            _dockSource?.Content is not { } moving || _dockDestination?.Content is not { } root ||
            !WindowBox(_tabs).Contains(position)) return null;
        var pane = PaneAtDockPoint(root, position);
        if (pane is null || NearestEdge(WindowBox(pane), position) is not { } edge) return null;
        return ProjectDockTarget(moving, pane, edge, WindowBox(pane));
    }

    private DockTarget? ProjectDockTarget(Control moving, TerminalView pane, TerminalDockEdge edge, RectangleF bounds)
    {
        bool first = DockFirst(edge);
        var orientation = DockOrientation(edge);
        float scale = Surface?.Scale ?? 1;
        var movingMinimum = moving.MinimumSize;
        var firstMinimum = first ? movingMinimum : pane.MinimumSize;
        var secondMinimum = first ? pane.MinimumSize : movingMinimum;
        var preview = SplitView.ReadInitialPanePlacement(bounds, orientation, EffectiveTheme.Metrics, scale,
            firstMinimum, secondMinimum, first);
        var remaining = SplitView.ReadInitialPanePlacement(bounds, orientation, EffectiveTheme.Metrics, scale,
            firstMinimum, secondMinimum, !first);
        return preview.IsEmpty || remaining.IsEmpty ? null : new(pane, edge, preview);
    }

    private static TerminalView? PaneAtDockPoint(Control root, PointF position)
    {
        if (!root.Visible || !WindowBox(root).Contains(position)) return null;
        if (root is TerminalView pane) return pane;
        if (root is not SplitView split) return null;
        var first = split.First is { } before ? PaneAtDockPoint(before, position) : null;
        return first ?? (split.Second is { } after ? PaneAtDockPoint(after, position) : null);
    }

    internal static TerminalDockEdge? NearestEdge(RectangleF bounds, PointF point)
    {
        // Normalize to each edge's actual hit band. At an exact corner tie, the horizontal split wins.
        var horizontal = Math.Min(64, bounds.Width * .25f);
        var vertical = Math.Min(64, bounds.Height * .25f);
        if (horizontal <= 0 || vertical <= 0 || !bounds.Contains(point)) return null;
        var left = (point.X - bounds.Left) / horizontal;
        var right = (bounds.Right - point.X) / horizontal;
        var top = (point.Y - bounds.Top) / vertical;
        var bottom = (bounds.Bottom - point.Y) / vertical;
        var across = Math.Min(left, right);
        var down = Math.Min(top, bottom);
        if (Math.Min(across, down) > 1) return null;
        return across <= down ? left <= right ? TerminalDockEdge.Left : TerminalDockEdge.Right
            : top <= bottom ? TerminalDockEdge.Top : TerminalDockEdge.Bottom;
    }

    internal bool DockTab(TabPage source, TerminalView target, TerminalDockEdge edge)
    {
        if (_closing || IsModalBlocked || !Enum.IsDefined(edge) || !IsTerminalPage(source) ||
            OwningTitlePage(target) is not { Content: { } targetRoot } destination ||
            destination == source || !IsTerminalPage(destination) || !VisibleWithin(target, targetRoot) ||
            source.Content is not { } moving || !Panes(moving).Any() ||
            FindSlot(targetRoot, target, content => destination.Content = content) is not { } targetSlot) return false;

        HideSearch(restoreFocus: false);
        source.Content = null;
        _tabs.Pages.Remove(source);
        PlaceDockedTab(source, moving, destination, target, edge, targetSlot, "docked");
        return true;
    }

    private void PlaceDockedTab(TabPage header, Control moving, TabPage destination, TerminalView target,
        TerminalDockEdge edge, Action<Control?> targetSlot, string operation)
    {
        var dock = new TerminalDockSplit(header, DockFirst(edge), DockOrientation(edge));
        targetSlot(null);
        dock.First = dock.DockFirst ? moving : target;
        dock.Second = dock.DockFirst ? target : moving;
        targetSlot(dock);
        _tabs.Select(destination);
        RefreshPageTitle(destination);
        RefreshHeaderTitles();
        FocusSelected();
        RequestSessionCheckpoint();
        TabDockingChanged?.Invoke(new(operation, ReadTabId(header), ReadTabId(destination), dock.EdgeName, target.ScriptId, null));
    }

    internal void QueueReturnDockedTab(TerminalDockSplit split) => QueueMoveToTab(split);

    private void RefreshSelectedTabChrome()
    {
        RefreshWindowTitle();
        if (_tabs.SelectedPage is not { Content: { } root } page || !_titles.TryGetValue(page, out var title))
        {
            _dockChrome.SetTarget(null);
            return;
        }

        foreach (var pane in Panes(root)) pane.RefreshMoveGrip(this);
        var groups = ReadDockLocations(root);
        if (groups.Length < 2)
        {
            if (groups.Length == 0) _dockChrome.SetPane(CanMovePane(title.Active) ? title.Active : null);
            else _dockChrome.SetTarget(groups[0].Split);
            return;
        }

        foreach (var (group, location) in groups)
        {
            if (group.Docked is not { } moving || !VisibleWithin(title.Active, moving)) continue;
            _dockChrome.SetTarget(group, location);
            return;
        }
        if (CanMovePane(title.Active)) _dockChrome.SetPane(title.Active);
        else _dockChrome.SetTarget(null, choose: true);
    }

    internal ValueTask<bool> ToggleDockReturnMenu(Control opener, InvocationContext invocation) =>
        _tabs.ToggleSelectedTabContext(invocation, opener, CreateDockReturnMenu);

    private static IEnumerable<TerminalDockSplit> VisibleDockGroups(Control root)
    {
        if (root is not SplitView { Visible: true } split) yield break;
        if (split.First is { } before)
            foreach (var dock in VisibleDockGroups(before)) yield return dock;
        if (split is TerminalDockSplit { DockFirst: true, Docked.Visible: true, Header: not null } left)
            yield return left;
        if (split.Second is { } after)
            foreach (var dock in VisibleDockGroups(after)) yield return dock;
        if (split is TerminalDockSplit { DockFirst: false, Docked.Visible: true, Header: not null } right)
            yield return right;
    }

    internal bool ReturnDockedTab(TerminalDockSplit split, int index) => MoveToTab(split, index);

    private TabPage? DockOwner(TerminalDockSplit split)
    {
        for (Control? ancestor = split.Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor is TabPage page && OwnsTab(page)) return page;
        return null;
    }

    private bool IsTerminalPage(TabPage? page) =>
        page?.Parent == _tabs && page.Content is TerminalView or SplitView && _titles.TryGetValue(page, out _);

    private static bool VisibleWithin(Control control, Control root)
    {
        for (Control? current = control; current is not null && current.Visible; current = current.Parent)
            if (current == root) return true;
        return false;
    }

    private static RectangleF WindowBox(Control control) => new(control.WindowOrigin, control.LocalBounds.Size);
    private static bool DockFirst(TerminalDockEdge edge) => edge is TerminalDockEdge.Left or TerminalDockEdge.Top;
    private static Orientation DockOrientation(TerminalDockEdge edge) => edge is TerminalDockEdge.Left or TerminalDockEdge.Right
        ? Orientation.Horizontal : Orientation.Vertical;

    private void ShowDockPreview(RectangleF bounds, bool split, RectangleF marker = default)
    {
        if (bounds.IsEmpty) { ClearDockPreview(); return; }
        if (_dockPreview is null)
        {
            _dockPreview = new();
            _dockPreview.Follow(bounds, split, marker);
            AddClientOverlay(_dockPreview);
        }
        else _dockPreview.Follow(bounds, split, marker);
    }

    internal void ClearDockPreview()
    {
        var preview = _dockPreview;
        _dockPreview = null;
        if (preview is not null) CompositionIfAny?.Remove(preview);
    }

    private sealed class DockPreview : VisualPart
    {
        private bool _split;
        private RectangleF _target;
        private RectangleF _marker;

        internal void Follow(RectangleF bounds, bool split, RectangleF marker)
        {
            if (_target == bounds && _split == split && _marker == marker) return;
            var previous = PaintBounds;
            _target = bounds;
            _split = split;
            _marker = marker;
            var paint = marker.IsEmpty ? bounds : RectangleF.Union(bounds, marker);
            SetPaintBounds(paint);
            if (previous == paint) InvalidateVisual();
        }

        public override SizeF Measure(SizeF available) => SizeF.Empty;
        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            var accent = context.Theme.Ring;
            context.Canvas.FillRectangle(_target, Color.FromArgb(_split ? 52 : 72, accent));
            context.Canvas.DrawRectangle(_target, accent, _split ? 2 : 1);
            if (!_marker.IsEmpty) context.Canvas.FillRectangle(_marker, accent);
        }
    }

    private readonly record struct DockTarget(TerminalView Pane, TerminalDockEdge Edge, RectangleF Preview);
}
