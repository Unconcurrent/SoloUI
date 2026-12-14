using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private WindowChildMembership? ReadWindowMembership(OwnedChildLifetime lifetime, Control child)
    {
        if (!ReferenceEquals(lifetime.Member, _windowControls)) { return null; }
        if (_history.WindowChildren.TryGetValue(child, out var existing) && existing.Attachment == child.Attachment)
        {
            return existing;
        }
        var current = new WindowChildMembership(child);
        _history.WindowChildren.AddOrUpdate(child, current);
        return current;
    }

    private void VerifyWindowMembership(WindowChildMembership? membership)
    {
        if (membership is not null && (membership.Child.Attachment != membership.Attachment ||
            !_history.WindowChildren.TryGetValue(membership.Child, out var current) || !ReferenceEquals(membership, current)))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
    }

    private OwnedPosition TrackWindowHistory(OwnedPosition position) =>
        position.ChildOwner is { } lifetime && position.Child is Control child && ReferenceEquals(lifetime.Member, _windowControls)
            ? position with { WindowMembership = ReadWindowMembership(lifetime, child) }
            : position;

    private void VerifyWindowReplay(OwnedPosition position, object? expected)
    {
        if (ReferenceEquals(expected, position.With)) { VerifyWindowMembership(position.WindowMembership); }
    }

    private static void RememberReinsertedWindowChild(OwnedPosition position)
    {
        if (position.WindowMembership is { } membership) { membership.Attachment = membership.Child.Attachment; }
    }

    private WindowPlacement ReadWindowPlacement() =>
        new(_original.PublicChildrenRevision, _document.Relationship(_original, _windowControls));

    private void VerifyWindowPlacement(WindowPlacement basis, int mutations)
    {
        if (!IsActive || _showing.IsRetiring || _original.Host != _showing ||
            _original.PublicChildrenRevision != unchecked(basis.Revision + mutations) ||
            _document.Relationship(_original, _windowControls) != basis.Recorded)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private bool PlaceWindowChild(WindowPlacement basis, Control child, DesignTable table, PointF point)
    {
        int attachment = child.ParentRevision;
        try
        {
            VerifyWindowPlacement(basis, 0);
            VerifyNewOwnedContent(child);
            if (!IsDetachedSlotChild(child)) { throw new OwnedChildStructureChangedException(); }
            var content = _original.ClientContentBounds;
            child.Location = new(point.X - content.X, point.Y - content.Y);
            _ = ReadWindowChildOutput(child, table);
            VerifyWindowPlacement(basis, 0);
            var position = TryInsert(_original, _windowControls, child, out var failure);
            if (position is null) { throw failure ?? new OwnedChildStructureChangedException(); }
            var (declarations, relations) = ReadWindowChildOutput(child, table);
            VerifyWindowPlacement(basis, 1);
            if (child.IsDisposingOrDisposed || child.Parent != _original || child.ParentRevision != unchecked(attachment + 1))
            {
                throw new OwnedChildStructureChangedException();
            }
            _document.Add(child, table);
            _document.Declarations.AddRange(declarations);
            foreach (var relation in relations) { _document.RestoreContent(child, relation.Member, relation); }
            FinishInsertion(position, [child]);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (attachment == child.ParentRevision && _document.Find(child) is null)
            {
                DisposeUnadopted(child, _windowControls, attachment);
            }
            ReportOwnedContentRefusal(failure);
            return false;
        }
    }

    private (List<DesignDeclaration>, DesignContentRelation[]) ReadWindowChildOutput(Control child, DesignTable table)
    {
        var declarations = new List<DesignDeclaration>();
        ReadOwnedReplacementDeclarations(child, table, declarations);
        var relations = ReadInitialContent(child, table).ToArray();
        _writer.VerifyReplacement(_document, table, child, declarations, relations, []);
        return (declarations, relations);
    }

    private readonly record struct WindowPlacement(int Revision, DesignContentRelation? Recorded);

    private sealed class WindowChildMembership(Control child)
    {
        internal Control Child { get; } = child;
        internal int Attachment { get; set; } = child.Attachment;
    }
}
