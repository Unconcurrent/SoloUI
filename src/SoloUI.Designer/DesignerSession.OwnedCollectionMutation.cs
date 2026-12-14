namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void PlaceModel(DesignCatalog.ToolboxEntry entry, object owner, DesignMember member)
    {
        try
        {
            var destination = CaptureTableColumnDestination(owner, member);
            var treeDestination = CaptureTreeDestination(owner, member);
            var child = entry.Table.CreateInstance();
            VerifyTableColumnDestination(destination);
            if (treeDestination is { } tree) { PlaceTreeNode(entry, child, tree); }
            else { _ = PlaceInstance(owner, member, child, entry.Table); }
        }
        catch (InvalidOperationException failure) when (
            failure is OwnedChildStructureChangedException || IsTreeCollectionMember(member))
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
    }

    private static bool ContainsAuthoredChild(object owner, DesignMember member, object child) =>
        member is IDesignItems items && LiveIndex(owner, items, child) >= 0 ||
        member is IDesignContent { Kind: DesignContentKind.Slot } slot && ReferenceEquals(slot.Read(owner), child);

    private void RemoveAuthoredStructure(OwnedPosition position)
    {
        VerifyAuthoringOwner(position.Owner);
        var tabAdmission = AdmitTabStructure(position.Owner, position.Member, position.Child);
        var toolTipAdmission = ReadToolTipEdge(position.Owner, position.Member);
        VerifyToolTipStart(toolTipAdmission);
        var childAdmission = ReadOwnedChildStructure(position.Owner, position.Member, position.Child);
        VerifyOwnedChildStart(childAdmission);
        var tableAdmission = ReadTableColumnChange(position.Owner, position.Member, position.Child);
        VerifyTableColumnStart(tableAdmission);
        if (position.Member is IDesignItems items)
        {
            int index = LiveIndex(position.Owner, items, position.Child);
            if (index < 0) { throw new InvalidOperationException("The selected object has left its authored container."); }
            try { items.RemoveAt(position.Owner, index); }
            catch (Exception failure) when ((childAdmission.HasValue || tableAdmission.HasValue) && failure is not OutOfMemoryException)
            {
                throw new OwnedChildStructureChangedException(failure);
            }
        }
        else if (position.Member is IDesignContent slot && ReferenceEquals(slot.Read(position.Owner), position.Child))
        {
            try { slot.Assign(position.Owner, null); }
            catch (Exception failure) when (toolTipAdmission.HasValue && failure is not OutOfMemoryException)
            {
                throw new ToolTipStructureChangedException(failure);
            }
            catch (Exception failure) when (childAdmission.HasValue && failure is not OutOfMemoryException)
            {
                throw new OwnedChildStructureChangedException(failure);
            }
        }
        else
        {
            throw new InvalidOperationException("The selected object has left its authored slot.");
        }
        VerifyTabStructureResult(tabAdmission, inserting: false);
        VerifyToolTipResult(toolTipAdmission, null);
        VerifyOwnedChildResult(childAdmission, inserting: false);
        VerifyTableColumnResult(tableAdmission, inserting: false);
    }
}
