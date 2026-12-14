using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly Button _ownedChildEarlier = new()
    {
        Name = "MoveGridEarlier",
        Text = "Move earlier",
        Style = ButtonStyle.Ghost,
    };
    private readonly Button _ownedChildLater = new()
    {
        Name = "MoveGridLater",
        Text = "Move later",
        Style = ButtonStyle.Ghost,
    };
    private readonly StackPanel _ownedChildActions = new() { Orientation = Orientation.Horizontal, Visible = false };

    private void UpdateOwnedChildSelection(object selected)
    {
        _ownedChildSelection = null;
        bool treeNode = UpdateOwnedTreeSelection(selected);
        bool table = UpdateTableColumnSelection(selected);
        bool popup = SelectWindowPopupStructure(selected);
        if (SelectTabStructure(selected) || table || treeNode) { return; }
        if (selected is not Control
            {
                Parent: Window or Grid or Panel or StackPanel or StatusBar or Toolbar or Popup or GridCell<Control>
            } child ||
            FindOwner(child) is not { ChildOwner: { } lifetime } position)
        {
            var member = selected switch
            {
                Window => _windowControls,
                Grid => _gridControls,
                Panel => _panelControls,
                StackPanel => _stackControls,
                StatusBar => _statusControls,
                Toolbar => _toolbarControls,
                Popup => _popupControls,
                GridCell<Control> => _gridContent,
                _ => null,
            };
            if (member is not null && selected is Control destination && ReadOwnedChildLifetime(destination, member) is { } own)
            {
                _ownedChildSelection = new(own, destination, destination.Attachment, destination.ParentRevision);
            }
            if (!popup) { _ownedChildActions.Visible = false; }
            return;
        }
        _ownedChildSelection = new(lifetime, child, child.Attachment, child.ParentRevision);
        if (lifetime.Controls is null || position.With is not object[] order)
        {
            _ownedChildActions.Visible = false;
            return;
        }

        string commandPrefix = lifetime.Owner switch
        {
            Window => "MoveWindow",
            Panel => "MovePanel",
            StackPanel => "MoveStack",
            StatusBar => "MoveStatus",
            Toolbar => "MoveToolbar",
            Popup => "MovePopup",
            _ => "MoveGrid",
        };
        _ownedChildEarlier.Name = commandPrefix + "Earlier";
        _ownedChildLater.Name = commandPrefix + "Later";
        _ownedChildActions.Visible = true;
        int index = Array.FindIndex(order, value => ReferenceEquals(value, child));
        bool current = OwnedChildRelationMatches(lifetime, order);
        _ownedChildEarlier.Enabled = current && index > 0;
        _ownedChildLater.Enabled = current && index >= 0 && index + 1 < order.Length;
    }

    private ValueTask MoveSelectedOwnedChild(int direction)
    {
        if (_selected is TreeNode node) { return MoveSelectedTreeNode(node, direction); }
        if (_selected is TableColumn column) { return MoveSelectedTableColumn(column, direction); }
        if (_tabStructureSelection is { Item: TabPage page } tab) { return MoveSelectedTabPage(tab, page, direction); }
        if (_selectedWindowPopup is { Popup: var popup }) { return MoveSelectedWindowPopup(popup, direction); }
        if (!IsActive || _selected is not Control child ||
            FindOwner(child) is not { ChildOwner: { Controls: not null } lifetime, With: object[] before } position ||
            !CanUseOwnedChildSelection(position))
        {
            return default;
        }

        int from = Array.FindIndex(before, value => ReferenceEquals(value, child));
        int to = from + direction;
        if (from < 0 || (uint)to >= (uint)before.Length) { return default; }
        var neighbor = (Control)before[to];
        var after = (object[])before.Clone();
        (after[from], after[to]) = (after[to], after[from]);
        var move = new OwnedChildMove(lifetime, child, neighbor,
            ReadWindowMembership(lifetime, child), ReadWindowMembership(lifetime, neighbor));
        try
        {
            PublishOwnedChildMove(move, before, after);
            RecordEdit(session => session.PublishOwnedChildMove(move, after, before),
                session => session.PublishOwnedChildMove(move, before, after));
        }
        catch (InvalidOperationException failure)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
        return default;
    }

    private void PublishOwnedChildMove(OwnedChildMove move, object[] expected, object[] desired)
    {
        var owner = move.Lifetime.Owner;
        var member = move.Lifetime.Member;
        var controls = move.Lifetime.Controls!;
        if (!IsCurrentOwnedChildOwner(move.Lifetime))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        if (!OwnedChildRelationMatches(move.Lifetime, expected))
        {
            throw new StaleHistoryException("The authored contents changed outside the designer.");
        }

        VerifyWindowMembership(move.ChildMembership);
        VerifyWindowMembership(move.NeighborMembership);

        int from = controls.IndexOf(move.Child);
        int to = controls.IndexOf(move.Neighbor);
        int childAttachment = move.Child.Attachment;
        int neighborAttachment = move.Neighbor.Attachment;
        int direction = Math.Sign(to - from);
        bool separated = Math.Abs(to - from) > 1;
        int revision = unchecked(owner.PublicChildrenRevision + (separated ? 2 : 1));
        try
        {
            owner.MovePublicChild(from, to);
            if (separated) { owner.MovePublicChild(to - direction, from); }
            owner.InvalidateSelectionOrder();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new OwnedChildStructureChangedException(failure);
        }

        if (!IsCurrentOwnedChildOwner(move.Lifetime) || owner.PublicChildrenRevision != revision ||
            move.Child.Attachment != childAttachment || move.Neighbor.Attachment != neighborAttachment ||
            !DeclaredChildren(owner, member).SequenceEqual(expected, ReferenceEqualityComparer.Instance) ||
            !controls.Where(_document.IsIncluded).SequenceEqual(desired, ReferenceEqualityComparer.Instance))
        {
            throw new OwnedChildStructureChangedException();
        }
        _document.RecordContent(owner, member, desired);
        _status.Text = string.Empty;
        RefreshTree();
        Select(move.Child);
    }

    private readonly record struct OwnedChildMove(OwnedChildLifetime Lifetime, Control Child, Control Neighbor,
        WindowChildMembership? ChildMembership, WindowChildMembership? NeighborMembership);
}
