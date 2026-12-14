using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private bool TryChangeParent(LayoutGesture gesture, PointF point)
    {
        var child = gesture.Control;
        if (_surface?.HitTest(point) is not { } hit || child is Window ||
            FindOwner(child) is not { Member: IDesignItems, ChildOwner.Controls: not null } source) { return false; }
        for (Control? cursor = hit; cursor is not null; cursor = cursor.Parent)
        {
            if (ReferenceEquals(cursor, child)) { return false; }
        }
        if (ReadToolboxPlacementSite(hit, child.GetType()) is not { } site ||
            site.Owner == gesture.Parent || site.Member is not IDesignItems ||
            site.Owner is not (Window or Panel or StackPanel or Grid)) { return false; }

        MoveToContainer(child, source, site, point.X - gesture.Start.X + gesture.Bounds.X, point.Y - gesture.Start.Y + gesture.Bounds.Y);
        RefreshTree();
        Select(child);
        return true;
    }

    private void MoveToContainer(Control child, OwnedPosition source, (Control Owner, DesignMember Member) site, float x, float y)
    {
        var before = SnapshotProperty(child, nameof(Control.Location));
        var bounds = SelectionOverlay.WindowBounds(site.Owner);
        var origin = site.Owner is Window window ? window.ClientContentBounds.Location :
            new PointF(bounds.X + site.Owner.Padding.Left, bounds.Y + site.Owner.Padding.Top);
        var location = new PointF(x - origin.X, y - origin.Y);
        source = TrackWindowHistory(source);
        var target = TrackWindowHistory(TransferChild(source, site.Owner, site.Member, null));
        if (site.Owner is Window or Panel)
        {
            child.Location = location;
            _document.Record(child, before.Member, before.Entry);
        }
        var after = SnapshotProperty(child, nameof(Control.Location));
        RecordEdit(session => session.ReplayTransfer(target, source, after, before),
            session => session.ReplayTransfer(source, target, before, after));
    }

    private OwnedPosition TransferChild(OwnedPosition source, object owner, DesignMember member, int? index)
    {
        VerifyContentForReplay(source, source.With);
        RemoveAuthoredStructure(source);
        _document.RecordContent(source.Owner, source.Member, source.Without);
        var placed = TryInsert(owner, member, source.Child, out var failure, index);
        if (placed is null)
        {
            if (source.Child is Control { Parent: null })
            {
                Reinsert(source, [], null);
            }
            throw failure ?? new OwnedChildStructureChangedException();
        }
        _document.RecordContent(owner, member, placed.With);
        return placed;
    }

    private void ReplayTransfer(OwnedPosition source, OwnedPosition destination, ValueSnapshot expected, ValueSnapshot restored)
    {
        VerifyContentForReplay(destination, destination.Without);
        if (!SameValueSnapshot(Snapshot(expected.Instance, expected.Member, expected.Entry), expected))
        {
            throw new StaleHistoryException("The placement changed outside the designer.");
        }
        TransferChild(source, destination.Owner, destination.Member, RestoreInsertionIndex(destination));
        RememberReinsertedCollection(destination);
        Restore(restored);
        RefreshTree();
        Select(destination.Child);
    }
}
