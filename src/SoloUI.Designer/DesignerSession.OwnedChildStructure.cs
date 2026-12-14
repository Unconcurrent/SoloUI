using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _windowControls =
        Window.DesignInfo.Members.Single(static member => member.Name == nameof(Window.Controls));
    private static readonly DesignMember _gridControls =
        Grid.DesignInfo.Members.Single(static member => member.Name == nameof(Grid.Controls));
    private static readonly DesignMember _panelControls =
        Panel.DesignInfo.Members.Single(static member => member.Name == nameof(Panel.Controls));
    private static readonly DesignMember _stackControls =
        StackPanel.DesignInfo.Members.Single(static member => member.Name == nameof(StackPanel.Controls));
    private static readonly DesignMember _statusControls =
        StatusBar.DesignInfo.Members.Single(static member => member.Name == nameof(StatusBar.Controls));
    private static readonly DesignMember _toolbarControls =
        Toolbar.DesignInfo.Members.Single(static member => member.Name == nameof(Toolbar.Controls));
    private static readonly DesignMember _popupControls =
        Popup.DesignInfo.Members.Single(static member => member.Name == nameof(Popup.Controls));
    private static readonly DesignMember _windowPopups =
        Window.DesignInfo.Members.Single(static member => member.Name == nameof(Window.Popups));
    private static readonly DesignMember _gridContent = GridCell<Control>.DesignInfo.Members.Single(static member =>
        member.Name == nameof(GridCell<Control>.Content));

    private static OwnedChildLifetime? ReadOwnedChildLifetime(object owner, DesignMember member) => owner switch
    {
        Window window when ReferenceEquals(member, _windowControls) =>
            new(window, member, window.Controls, window.Attachment, window.ParentRevision, null, 0),
        Grid grid when ReferenceEquals(member, _gridControls) =>
            new(grid, member, grid.Controls, grid.Attachment, grid.ParentRevision, null, 0),
        Panel panel when ReferenceEquals(member, _panelControls) =>
            new(panel, member, panel.Controls, panel.Attachment, panel.ParentRevision, null, 0),
        StackPanel stack when ReferenceEquals(member, _stackControls) =>
            new(stack, member, stack.Controls, stack.Attachment, stack.ParentRevision, null, 0),
        StatusBar bar when ReferenceEquals(member, _statusControls) =>
            new(bar, member, bar.Controls, bar.Attachment, bar.ParentRevision, null, 0),
        Toolbar bar when ReferenceEquals(member, _toolbarControls) =>
            new(bar, member, bar.Controls, bar.Attachment, bar.ParentRevision, null, 0),
        Popup popup when ReferenceEquals(member, _popupControls) =>
            new(popup, member, popup.Controls, popup.Attachment, popup.ParentRevision, null, 0),
        GridCell<Control> cell when ReferenceEquals(member, _gridContent) =>
            new(cell, member, null, cell.Attachment, cell.ParentRevision,
                cell.Parent as Grid, cell.Parent is Grid grid ? grid.Attachment : 0),
        _ => null,
    };

    private OwnedChildStructure? ReadOwnedChildStructure(object owner, DesignMember member, object child) =>
        ReadOwnedChildLifetime(owner, member) is { } lifetime && child is Control control
            ? new(lifetime, control, control.ParentRevision, lifetime.Owner.PublicChildrenRevision,
                _document.Relationship(owner, member))
            : null;

    private void VerifyOwnedChildStart(OwnedChildStructure? admission)
    {
        if (admission is not { } operation) { return; }
        object? expected = operation.Lifetime.Controls is not null
            ? operation.Recorded?.Value ?? Array.Empty<object>()
            : operation.Recorded?.Value;
        if (!OwnedChildRelationMatches(operation.Lifetime, expected))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void VerifyOwnedChildResult(OwnedChildStructure? admission, bool inserting)
    {
        if (admission is not { } operation) { return; }
        var owner = operation.Lifetime.Owner;
        var child = operation.Child;
        if (!IsCurrentOwnedChildOwner(operation.Lifetime) ||
            owner.PublicChildrenRevision != unchecked(operation.Revision + 1) ||
            child.ParentRevision != unchecked(operation.ParentRevision + 1) ||
            child.IsDisposingOrDisposed || !ReferenceEquals(child.Parent, inserting ? owner : null) ||
            _document.Relationship(owner, operation.Lifetime.Member) != operation.Recorded)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private bool IsCurrentOwnedChildOwner(OwnedChildLifetime lifetime) =>
        IsActive && !_showing.IsRetiring && ReadOwnedChildLifetime(lifetime.Owner, lifetime.Member) == lifetime &&
        (lifetime.Owner is not Window window || window.Host == _showing) &&
        IsLiveAuthoringOwner(lifetime.Owner) && HasRecordedPopupOwner(lifetime);

    private bool HasRecordedPopupOwner(OwnedChildLifetime lifetime) =>
        lifetime.Owner is not Popup popup ||
        popup.Parent is null && ReferenceEquals(popup.OwnerWindow, _original) &&
        _original.Popups.Contains(popup, ReferenceEqualityComparer.Instance) &&
        _document.Relationship(_original, _windowPopups)?.Value is IEnumerable<object> recorded &&
        recorded.Contains(popup, ReferenceEqualityComparer.Instance);


    private bool OwnedChildRelationMatches(OwnedChildLifetime lifetime, object? expected)
    {
        if (!HasRecordedPopupOwner(lifetime)) { return false; }
        if (lifetime.Controls is { } controls && expected is IEnumerable<object> ordered)
        {
            return DeclaredChildren(lifetime.Owner, lifetime.Member).SequenceEqual(ordered, ReferenceEqualityComparer.Instance) &&
                controls.Where(_document.IsIncluded).SequenceEqual(ordered, ReferenceEqualityComparer.Instance);
        }
        return lifetime.Owner is GridCell<Control> cell && ReferenceEquals(cell.Content, expected) &&
            ReferenceEquals(_document.Relationship(cell, lifetime.Member)?.Value, expected);
    }

    private void VerifyOwnedChildHistory(OwnedPosition position, OwnedChildLifetime lifetime, object? expected)
    {
        if (!IsCurrentOwnedChildOwner(lifetime) || position.Child is Control { IsDisposingOrDisposed: true })
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        VerifyWindowReplay(position, expected);
        if (!OwnedChildRelationMatches(lifetime, expected))
        {
            throw new StaleHistoryException("The authored contents changed outside the designer.");
        }
    }

    private OwnedPosition? ReadInsertedPosition(object owner, DesignMember member, object child, IDesignItems items,
        OwnedChildLifetime? childOwner, TableColumnOwner? tableOwner, int? tabAttachment)
    {
        int index = LiveIndex(owner, items, child);
        if (index < 0) { return null; }

        object[] before = DeclaredChildren(owner, member);
        int authoredIndex = before.Length;
        for (int next = index + 1; next < items.Count(owner); next++)
        {
            object? candidate = items.ReadAt(owner, next);
            int recorded = Array.FindIndex(before, entry => ReferenceEquals(entry, candidate));
            if (recorded < 0) { continue; }
            authoredIndex = recorded;
            break;
        }
        object[] after = [.. before.Take(authoredIndex), child, .. before.Skip(authoredIndex)];
        return new(owner, member, before, after, child, index, ChildOwner: childOwner, TableOwner: tableOwner,
            TabAttachment: tabAttachment);
    }

    private static int? RestoreInsertionIndex(OwnedPosition position)
    {
        if (position.With is not object[] order || position.Member is not IDesignItems items ||
            position.ChildOwner?.Controls is null && !position.TabAttachment.HasValue)
        {
            return position.LiveIndex < 0 ? null : position.LiveIndex;
        }
        int ordinal = Array.FindIndex(order, sibling => ReferenceEquals(sibling, position.Child));
        if (ordinal < 0) { throw new StaleHistoryException("The authored order changed."); }
        if (ordinal + 1 < order.Length) { return LiveIndex(position.Owner, items, order[ordinal + 1]); }
        if (ordinal > 0) { return LiveIndex(position.Owner, items, order[ordinal - 1]) + 1; }
        return items.Count(position.Owner);
    }

    private OwnedChildSelection? _ownedChildSelection;

    private bool CanUseOwnedChildSelection(OwnedPosition position)
    {
        if (position.ChildOwner is not { } owner) { return true; }
        if (_ownedChildSelection is { } selection && ReferenceEquals(selection.Child, position.Child) &&
            selection.Lifetime == owner && IsCurrentOwnedChildSelection(selection))
        {
            return true;
        }
        _status.Text = "The container changed. Select its current child before editing.";
        return false;
    }

    private bool IsCurrentOwnedChildSelection(OwnedChildSelection selection) =>
        ReferenceEquals(_ownedChildSelection, selection) && ReferenceEquals(_selected, selection.Child) &&
        selection.Child.ParentRevision == selection.ParentRevision && selection.Child.Attachment == selection.Attachment &&
        IsCurrentOwnedChildOwner(selection.Lifetime);

    private OwnedChildCloneAdmission? ReadOwnedChildClone(object owner, DesignMember member, OwnedChildSelection? selection)
    {
        if (ReadOwnedChildLifetime(owner, member) is not { } lifetime) { return null; }
        if (selection is null || !IsCurrentOwnedChildSelection(selection) ||
            owner is Popup && !IsCurrentOwnedChildOwner(lifetime))
        {
            throw new OwnedChildStructureChangedException();
        }
        return new(selection, lifetime, lifetime.Owner.PublicChildrenRevision, _document.Relationship(owner, member));
    }

    private void VerifyOwnedChildClone(OwnedChildCloneAdmission? admission, bool inserted)
    {
        if (admission is not { } current) { return; }
        if (!IsCurrentOwnedChildSelection(current.Selection) || !IsCurrentOwnedChildOwner(current.Destination) ||
            current.Destination.Owner.PublicChildrenRevision != unchecked(current.Revision + (inserted ? 1 : 0)) ||
            _document.Relationship(current.Destination.Owner, current.Destination.Member) != current.Recorded)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private readonly record struct OwnedChildLifetime(Control Owner, DesignMember Member, ControlCollection? Controls,
        int Attachment, int ParentRevision, Grid? ParentGrid, int GridAttachment);
    private sealed record OwnedChildSelection(OwnedChildLifetime Lifetime, Control Child, int Attachment, int ParentRevision);
    private readonly record struct OwnedChildCloneAdmission(OwnedChildSelection Selection, OwnedChildLifetime Destination,
        int Revision, DesignContentRelation? Recorded);
    private readonly record struct OwnedChildStructure(OwnedChildLifetime Lifetime, Control Child, int ParentRevision,
        int Revision, DesignContentRelation? Recorded);

    private sealed class OwnedChildStructureChangedException(Exception? inner = null) :
        InvalidOperationException("The application changed the container during the structure edit.", inner);

    private OwnedPosition TrackCollectionHistory(OwnedPosition position, object[] subtree) =>
        TrackTreeHistory(TrackWindowHistory(TrackTabHistory(TrackColumnHistory(position))), subtree);

    private void RememberReinsertedCollection(OwnedPosition position)
    {
        RememberReinsertedColumn(position);
        RememberReinsertedTab(position);
        RememberReinsertedWindowChild(position);
        RememberRestoredTree(position);
    }

    private static int LiveIndex(object owner, IDesignItems items, object child)
    {
        for (int index = 0; index < items.Count(owner); index++)
        {
            if (ReferenceEquals(items.ReadAt(owner, index), child)) { return index; }
        }
        return -1;
    }
}
