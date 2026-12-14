using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private RevealPress? _revealPress;
    private RevealFocus? _revealFocus;
    private int _revealRevision;

    private ValueTask RouteOriginalPointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (HandleArmedToolboxPointer(pointer, surface)) { ClearRevealNavigation(); return default; }
        if (RouteSelectionPointer(pointer, surface)) { ClearRevealNavigation(); return default; }
        if (TryBeginLayoutHandle(pointer, surface)) { ClearRevealNavigation(); return default; }
        if (HandleViewportBarPointer(pointer, surface)) { return default; }
        if (HandleSplitDividerPointer(pointer, surface)) { return default; }
        if (_revealPress is { } press && press.Gesture.Matches(pointer))
        {
            return ContinueRevealPress(press, pointer, surface);
        }
        if (_revealPress is not null) { ClearRevealNavigation(); }
        if (_layout is null && pointer.Button == PointerButton.Left && pointer.Buttons == PointerButtons.Left)
        {
            ClearRevealNavigation();
            if (HandleDesignCalendarButton(pointer, surface) || HandleDesignMenuTitle(pointer, surface)) { return default; }
            if (ReadRevealHit(pointer, surface) is { } target &&
                surface.TrackPointerGesture(pointer) is { } gesture)
            {
                _revealPress = new(gesture, target, pointer.WindowPosition, _showing.Root.FocusEpoch);
                RefreshRevealCue();
                return default;
            }
        }
        HandlePointer(pointer, surface);
        return default;
    }

    private bool TryBeginLayoutHandle(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_layout is not null || _revealPress is not null || pointer.Button != PointerButton.Left ||
            pointer.Buttons != PointerButtons.Left || Selection is not { } selected) { return false; }
        var handle = ReadLayoutHandle(pointer.WindowPosition);
        if (handle == Edges.None) { return HitsLayoutHandle(pointer.WindowPosition); }
        if (surface.TrackPointerGesture(pointer) is not { } gesture) { return false; }
        BeginLayout(gesture, selected, pointer.WindowPosition, handle);
        return _layout is not null || _selectionDrag is not null;
    }

    private RevealTarget? ReadRevealHit(PointerEventArgs pointer, DesignSurface surface)
    {
        var hit = surface.HitTest(pointer.WindowPosition);
        if (hit is not { CanTakeInput: true }) { return null; }
        var point = pointer.GetPosition(hit);
        if (pointer.Modifiers == KeyModifiers.None && hit is TabStrip tabs && tabs.RevealView.GetType() == typeof(TabView) &&
            tabs.ReadRevealTab(point) is { } page)
        {
            return new(tabs, page, RevealKind.Tab, tabs.Attachment, page.Attachment);
        }
        if (hit is TableView table && table.GetType() == typeof(TableView)) { return ReadRevealHeader(table, point, pointer.Modifiers); }
        return pointer.Modifiers == KeyModifiers.None && hit is TreeView tree && tree.GetType() == typeof(TreeView)
            ? ReadRevealRow(tree, point) : null;
    }

    private RevealTarget? ReadRevealHeader(TableView table, PointF point, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None && modifiers != Shortcut.PrimaryModifier) { return null; }
        bool sort = modifiers == KeyModifiers.None;
        if (table.ReadDesignHeader(point, sort) is not { } column ||
            !sort && !IsLiveAuthoringOwner(column)) { return null; }
        return new(table, column, sort ? RevealKind.Sort : RevealKind.Model, table.Attachment, column.Membership,
            sort ? table.ReadHeaderNavigation(column) : null);
    }

    private RevealTarget? ReadRevealRow(TreeView tree, PointF point)
    {
        if (!tree.ReadDesignTreeRow(point, out var node, out bool disclosure) || node is null) { return null; }
        if (disclosure) { return new(tree, node, RevealKind.Branch, tree.Attachment, node.Membership); }
        return IsLiveAuthoringOwner(node) ? new(tree, node, RevealKind.Model, tree.Attachment, node.Membership) : null;
    }

    private ValueTask ContinueRevealPress(RevealPress press, PointerEventArgs pointer, DesignSurface surface)
    {
        if (pointer.OutsideSurface || ExceededRevealThreshold(press.Start, pointer) ||
            _showing.Root.FocusEpoch != press.Epoch)
        {
            ClearRevealNavigation();
            return default;
        }
        if (pointer.Button == PointerButton.None) { return default; }
        _revealPress = null;
        RefreshRevealCue();
        return pointer.Button == PointerButton.Left && pointer.Buttons == PointerButtons.None &&
            ReadRevealHit(pointer, surface) is { } released && press.Target.Matches(released) &&
            IsRevealTargetCurrent(press.Target) && RevealBounds(press.Target) is not null
            ? RunReveal(press.Target, press.Epoch) : default;
    }

    private bool ExceededRevealThreshold(PointF origin, PointerEventArgs pointer)
    {
        float threshold = MathF.Max(0, _showing.Root.DragThreshold);
        foreach (var point in pointer.IntermediateWindowPositions)
        {
            if (BeyondRevealThreshold(origin, point, threshold)) { return true; }
        }
        return BeyondRevealThreshold(origin, pointer.WindowPosition, threshold);
    }

    private static bool BeyondRevealThreshold(PointF origin, PointF point, float threshold)
    {
        float x = point.X - origin.X;
        float y = point.Y - origin.Y;
        return x * x + y * y > threshold * threshold;
    }

    private async ValueTask RunReveal(RevealTarget target, int epoch)
    {
        int revision = _revealRevision;
        switch (target.Kind)
        {
            case RevealKind.Tab:
                RevealTab(target, epoch, revision);
                return;
            case RevealKind.Branch:
                await ((TreeView)target.Region).DesignToggleBranch((TreeNode)target.Item);
                break;
            case RevealKind.Sort:
                await ((TableView)target.Region).SortHeader((TableColumn)target.Item);
                return;
            case RevealKind.Model:
                if (IsLiveAuthoringOwner(target.Item)) { _ = SelectFromUser(target.Item); }
                return;
        }
        PublishRevealFocus(target, epoch, revision);
    }

    private void RevealTab(RevealTarget target, int epoch, int revision)
    {
        var root = _showing.Root;
        bool mayGrant = OwnsRevealKeyboard(epoch);
        int keyboardEpoch = root.FocusEpoch - root.ContentFocusEpoch;
        ((TabStrip)target.Region).RevealView.Select((TabPage)target.Item);
        // Hiding the formerly focused page can move ordinary focus without leaving this native surface.
        if (mayGrant && keyboardEpoch == root.FocusEpoch - root.ContentFocusEpoch)
        {
            PublishRevealFocus(target, root.FocusEpoch, revision);
        }
    }

    private bool IsRevealTargetCurrent(RevealTarget target) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        target.Region.Attachment == target.Attachment && target.Region.CanTakeInput &&
        SelectionOverlay.IsOnPreview(_original, target.Region) && IsRevealItemCurrent(target);

    private static bool IsRevealItemCurrent(RevealTarget target) => (target.Region, target.Item) switch
    {
        (TabStrip tabs, TabPage page) => page.Attachment == target.Membership && ReferenceEquals(page.Parent, tabs.RevealView),
        (TableView table, TableColumn column) => ReferenceEquals(column.Table, table) && column.Membership == target.Membership &&
            (target.Kind != RevealKind.Sort || column.Sortable && target.Header == table.ReadHeaderNavigation(column)),
        (TreeView tree, TreeNode node) => node.Membership == target.Membership && ReferenceEquals(node.Tree, tree) &&
            tree.IsDesignTreeRowVisible(node),
        (SplitterBar divider, SplitDividerBasis basis) => basis.IsCurrent(divider),
        _ => false,
    };

    private void PublishRevealFocus(RevealTarget target, int epoch, int revision)
    {
        if (_revealRevision != revision || !OwnsRevealKeyboard(epoch) || !IsRevealTargetCurrent(target) ||
            target.Region is TabStrip tabs && !ReferenceEquals(tabs.RevealView.SelectedPage, target.Item)) { return; }
        _revealFocus = new(target, epoch);
        // Selecting an overflowing tab can scroll it into view during the next arrange.
        _showing.Root.RequestFrame();
    }

    private bool OwnsRevealKeyboard(int epoch) => _showing.Root.HoldsKeyboard && _showing.Root.FocusEpoch == epoch;

    private void RevealKeyboardChanged()
    {
        if (!_showing.Root.HoldsKeyboard) { ClearRevealNavigation(); }
        else { RefreshRevealCue(); }
    }

    private ValueTask HandleRevealKey(KeyEventArgs key)
    {
        if (!key.IsDown || key.IsRepeat) { return default; }
        if ((key.Key == Key.Escape && key.Modifiers == KeyModifiers.None) ||
            (key.Key == Key.Tab && key.Modifiers is KeyModifiers.None or KeyModifiers.Shift))
        {
            ClearRevealNavigation();
            return default;
        }
        if (key.Modifiers != KeyModifiers.None || _revealFocus is not { } focus ||
            !IsRevealNavigationKey(focus.Target.Region, key.Key)) { return default; }
        if (IsRevealFocusCurrent(focus))
        {
            // Queued input can reach the newly selected tab before the frame that scrolls it into view.
            _showing.Frame.SettleCurrentLayout(_showing.Root);
        }
        RefreshRevealCue();
        if (!ReferenceEquals(_revealFocus, focus)) { return default; }
        return focus.Target.Region switch
        {
            TabStrip tabs when tabs.RevealTabStep(key.Key) is { } page =>
                RunReveal(new(tabs, page, RevealKind.Tab, tabs.Attachment, page.Attachment), focus.Epoch),
            TreeView tree when key.Key is Key.Left or Key.Right => StepRevealTree(tree, focus, key.Key),
            SplitterBar divider => StepRevealDivider(divider, key.Key),
            _ => default,
        };
    }

    private static bool IsRevealNavigationKey(Control region, Key key) => region switch
    {
        SplitterBar divider => divider.DividerKeyDirection(key) != 0,
        TabStrip => key is Key.Left or Key.Right or Key.Home or Key.End,
        _ => key is Key.Left or Key.Right,
    };

    private ValueTask StepRevealTree(TreeView tree, RevealFocus focus, Key key)
    {
        var node = (TreeNode)focus.Target.Item;
        if ((key == Key.Left && node.IsExpanded) || (key == Key.Right && !node.IsExpanded && node.HasChildren))
        {
            return RunReveal(focus.Target, focus.Epoch);
        }
        if (TreeView.DesignTreeStep(node, key) is { } next)
        {
            PublishRevealFocus(new(tree, next, RevealKind.Branch, tree.Attachment, next.Membership), focus.Epoch, _revealRevision);
        }
        return default;
    }

    private void RefreshRevealCue()
    {
        var pressBounds = ReadRevealPressBounds();
        if (pressBounds is null)
        {
            _revealPress = null;
        }
        var focusBounds = ReadRevealFocusBounds();
        if (_revealFocus is not null && focusBounds is null)
        {
            _revealFocus = null;
            _revealRevision++;
        }
        SetRevealCue(pressBounds ?? focusBounds);
    }

    private RectangleF? ReadRevealPressBounds()
    {
        if (_revealPress is not { } press || !press.Gesture.IsActive || _showing.Root.FocusEpoch != press.Epoch ||
            !IsRevealTargetCurrent(press.Target))
        {
            return null;
        }
        return RevealBounds(press.Target);
    }

    private RectangleF? ReadRevealFocusBounds()
    {
        return _revealFocus is { } focus && IsRevealFocusCurrent(focus) ? RevealBounds(focus.Target) : null;
    }

    private bool IsRevealFocusCurrent(RevealFocus focus) =>
        OwnsRevealKeyboard(focus.Epoch) && IsRevealTargetCurrent(focus.Target) &&
        (focus.Target.Region is not TabStrip tabs || ReferenceEquals(tabs.RevealView.SelectedPage, focus.Target.Item));

    private static RectangleF? RevealBounds(RevealTarget target)
    {
        var bounds = (target.Region, target.Item) switch
        {
            (TabStrip tabs, TabPage page) => tabs.RevealTabBounds(page),
            (TreeView tree, TreeNode node) => tree.DesignTreeRowBounds(node),
            (TableView table, TableColumn column) => table.DesignHeaderBounds(column),
            (SplitterBar divider, SplitDividerBasis) => divider.LocalBounds,
            _ => RectangleF.Empty,
        };
        float scale = target.Region.Surface!.Scale;
        bounds.Offset(target.Region.WindowOrigin);
        var image = Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(bounds.Left, scale), LayoutRounding.PhysicalEdge(bounds.Top, scale),
            LayoutRounding.PhysicalEdge(bounds.Right, scale), LayoutRounding.PhysicalEdge(bounds.Bottom, scale));
        var visible = Rectangle.Intersect(image, WindowFrame.ClipOf(target.Region));
        return visible is { Width: > 0, Height: > 0 }
            ? new RectangleF(visible.X / scale, visible.Y / scale, visible.Width / scale, visible.Height / scale) : null;
    }

    private void ClearRevealNavigation()
    {
        _revealRevision++;
        _revealPress = null;
        _revealFocus = null;
        SetRevealCue(null);
    }

    private void SetRevealCue(RectangleF? next)
    {
        var previous = _overlay.RevealCue;
        if (next == previous) { return; }
        _overlay.RevealCue = next;
        if (!IsActive || _surface is not { } surface) { return; }
        if (previous is { } oldBounds) { surface.DamageOverlay(_overlay.Damage(oldBounds)); }
        if (next is { } newBounds) { surface.DamageOverlay(_overlay.Damage(newBounds)); }
    }

    private enum RevealKind { Tab, Sort, Branch, Model, Divider }

    private readonly record struct RevealTarget(Control Region, object Item, RevealKind Kind, int Attachment, int Membership,
        TableView.HeaderNavigation? Header = null)
    {
        internal bool Matches(RevealTarget other) => ReferenceEquals(Region, other.Region) && ReferenceEquals(Item, other.Item) &&
            Kind == other.Kind && Attachment == other.Attachment && Membership == other.Membership && Header == other.Header;
    }

    private sealed record RevealPress(DesignPointerGesture Gesture, RevealTarget Target, PointF Start, int Epoch);
    private sealed record RevealFocus(RevealTarget Target, int Epoch);
}
