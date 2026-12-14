using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _treeRoots = TreeView.DesignInfo.Members.Single(member => member.Name == nameof(TreeView.Nodes));
    private static readonly DesignMember _treeChildren = TreeNode.DesignInfo.Members.Single(
        member => member.Name == nameof(TreeNode.Children));

    private TreeNodeSelection? _selectedTreeNode;

    private static TreeCollectionOwner? ReadTreeCollectionOwner(object owner, DesignMember member)
    {
        if (ReferenceEquals(member, _treeRoots) && owner is TreeView tree)
        {
            return new(tree, null, tree.Nodes, member, tree.Attachment, 0);
        }
        if (ReferenceEquals(member, _treeChildren) && owner is TreeNode { Tree: { } host } parent)
        {
            return new(host, parent, parent.Children, member, host.Attachment, parent.Membership);
        }
        return null;
    }

    private bool IsCurrentTreeCollection(TreeCollectionOwner owner) =>
        IsActive && !_showing.IsRetiring && owner.Tree.Attachment == owner.Attachment &&
        (owner.Parent is null || owner.Parent.Tree == owner.Tree && owner.Parent.Membership == owner.ParentMembership) &&
        IsLiveAuthoringOwner(owner.Instance);

    private bool MatchesTreeOrder(TreeCollectionOwner owner, object[] expected) =>
        DeclaredChildren(owner.Instance, owner.Member).SequenceEqual(expected, ReferenceEqualityComparer.Instance) &&
        MatchesLiveTreeOrder(owner, expected);

    private bool MatchesLiveTreeOrder(TreeCollectionOwner owner, object[] expected) =>
        owner.Nodes.Where(_document.IsIncluded).SequenceEqual(expected, ReferenceEqualityComparer.Instance);

    private bool UpdateOwnedTreeSelection(object selected)
    {
        _selectedTreeNode = selected switch
        {
            TreeView view => new(view, view, view.Attachment, 0),
            TreeNode { Tree: { } view } node => new(node, view, view.Attachment, node.Membership),
            _ => null,
        };
        if (selected is not TreeNode nodeItem ||
            FindOwner(nodeItem) is not { TreeOwner: { } owner, With: object[] order })
        {
            return false;
        }

        _ownedChildActions.Visible = true;
        _ownedChildEarlier.Name = "MoveTreeNodeEarlier";
        _ownedChildLater.Name = "MoveTreeNodeLater";
        int index = Array.FindIndex(order, member => ReferenceEquals(member, nodeItem));
        bool current = IsCurrentTreeSelection(owner) && MatchesTreeOrder(owner, order);
        _ownedChildEarlier.Enabled = current && index > 0;
        _ownedChildLater.Enabled = current && index >= 0 && index + 1 < order.Length;
        return true;
    }

    private bool IsCurrentTreeSelection(TreeCollectionOwner owner) =>
        _selectedTreeNode is { } selection && ReferenceEquals(_selected, selection.Item) && selection.Tree == owner.Tree &&
        selection.Attachment == owner.Attachment && IsCurrentTreeCollection(owner) &&
        (ReferenceEquals(selection.Item, owner.Instance) && owner.Parent is null || selection.Item is TreeNode node &&
            node.Tree == owner.Tree && node.Membership == selection.Membership &&
            (ReferenceEquals(node, owner.Parent) || owner.Nodes.IndexOf(node) >= 0));

    private bool CanUseTreeNodeSelection(TreeCollectionOwner? owner)
    {
        if (owner is null || IsCurrentTreeSelection(owner.Value)) { return true; }
        _status.Text = "The tree changed. Select its current node before editing.";
        return false;
    }

    private ValueTask MoveSelectedTreeNode(TreeNode node, int direction)
    {
        if (FindOwner(node) is not { TreeOwner: { } owner, With: object[] before } || !CanUseTreeNodeSelection(owner))
        {
            return default;
        }

        int from = Array.FindIndex(before, item => ReferenceEquals(item, node));
        int to = from + direction;
        if (from < 0 || (uint)to >= (uint)before.Length) { return default; }

        var neighbor = (TreeNode)before[to];
        var history = CaptureTreeHistory(owner, [node, neighbor]);
        var after = (object[])before.Clone();
        (after[from], after[to]) = (after[to], after[from]);
        try
        {
            PublishTreeMove(history, before, after);
            RecordEdit(session => session.PublishTreeMove(history, after, before),
                session => session.PublishTreeMove(history, before, after));
        }
        catch (InvalidOperationException failure)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
        return default;
    }

    private void PublishTreeMove(TreeCollectionHistory history, object[] expected, object[] desired)
    {
        var owner = VerifyTreeHistoryOwner(history, expected);
        if (!history.Nodes.All(IsCurrentTreeNodeLifetime)) { throw new StaleHistoryException(_retiredObjectMessage); }

        var edit = CaptureTreeStructure(owner);
        try
        {
            if (!owner.Nodes.SwapAttachedSiblings(history.Nodes[0].Node, history.Nodes[1].Node))
            {
                throw new OwnedChildStructureChangedException();
            }
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new OwnedChildStructureChangedException(failure);
        }
        VerifyTreeStructure(edit, changed: true);
        if (!MatchesLiveTreeOrder(owner, desired)) { throw new OwnedChildStructureChangedException(); }
        _document.RecordContent(owner.Instance, owner.Member, desired);
        _status.Text = string.Empty;
        RefreshTree();
        Select(history.Nodes[0].Node);
    }

    private TreeStructure CaptureTreeStructure(TreeCollectionOwner owner) =>
        new(owner, owner.Nodes.Revision, _document.Relationship(owner.Instance, owner.Member));

    private void VerifyTreeStructure(TreeStructure edit, bool changed)
    {
        var owner = edit.Owner;
        if (!IsCurrentTreeCollection(owner) || owner.Nodes.Revision != unchecked(edit.Revision + (changed ? 1 : 0)) ||
            _document.Relationship(owner.Instance, owner.Member) != edit.Saved)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private static bool IsTreeCollectionMember(DesignMember member) =>
        ReferenceEquals(member, _treeRoots) || ReferenceEquals(member, _treeChildren);

    private TreeDestination? CaptureTreeDestination(object owner, DesignMember member)
    {
        if (!IsTreeCollectionMember(member)) { return null; }
        if (ReadTreeCollectionOwner(owner, member) is not { } current ||
            !IsCurrentTreeSelection(current) || _selectedTreeNode is not { } selection)
        {
            throw new OwnedChildStructureChangedException();
        }
        return new(selection, CaptureTreeStructure(current));
    }

    private void VerifyTreeDestination(TreeDestination? destination, bool inserted = false)
    {
        if (destination is not { } current) { return; }
        if (!ReferenceEquals(current.Selection, _selectedTreeNode) || !IsCurrentTreeSelection(current.Structure.Owner))
        {
            throw new OwnedChildStructureChangedException();
        }
        VerifyTreeStructure(current.Structure, inserted);
    }

    private void VerifyTreeInsertion(TreeCollectionOwner owner, TreeNode node, int membership, TreeStructure edit)
    {
        VerifyTreeStructure(edit, changed: true);
        if (node.Membership != unchecked(membership + 1) || node.Tree != owner.Tree ||
            !ReferenceEquals(node.Parent, owner.Parent) || owner.Nodes.IndexOf(node) < 0)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private OwnedPosition? TryInsertTreeNode(TreeCollectionOwner owner, TreeNode node, int? index, out Exception? failure)
    {
        failure = null;
        try
        {
            VerifyTreeStart(owner);
            var edit = CaptureTreeStructure(owner);
            int membership = node.Membership;
            owner.Nodes.Insert(index ?? owner.Nodes.Count, node);
            VerifyTreeInsertion(owner, node, membership, edit);
            var position = ReadInsertedPosition(owner.Instance, owner.Member, node, (IDesignItems)owner.Member,
                childOwner: null, tableOwner: null, tabAttachment: null);
            return position is null ? null : position with { TreeOwner = owner };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            failure = error;
            return null;
        }
    }

    private void RemoveTreeNode(TreeCollectionOwner owner, TreeNode node)
    {
        VerifyTreeStart(owner);
        var edit = CaptureTreeStructure(owner);
        int membership = node.Membership;
        try
        {
            if (!owner.Nodes.Remove(node)) { throw new OwnedChildStructureChangedException(); }
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new OwnedChildStructureChangedException(failure);
        }
        VerifyTreeStructure(edit, changed: true);
        if (node.Tree is not null || node.Parent is not null || node.Membership != unchecked(membership + 1))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void VerifyTreeStart(TreeCollectionOwner owner)
    {
        if (!IsCurrentTreeCollection(owner) || !MatchesLiveTreeOrder(owner, DeclaredChildren(owner.Instance, owner.Member)))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private TreeCollectionHistory CaptureTreeHistory(TreeCollectionOwner owner, IEnumerable<TreeNode> nodes) =>
        new(owner, owner.Parent is { } parent ? CaptureTreeNodeLifetime(parent) : null,
            nodes.Select(CaptureTreeNodeLifetime).ToArray());

    private TreeNodeLifetime CaptureTreeNodeLifetime(TreeNode node)
    {
        if (!_history.TreeNodes.TryGetValue(node, out var lifetime) || lifetime.Membership != node.Membership)
        {
            lifetime = new(node);
            _history.TreeNodes.AddOrUpdate(node, lifetime);
        }
        return lifetime;
    }

    private bool IsCurrentTreeNodeLifetime(TreeNodeLifetime lifetime) =>
        _history.TreeNodes.TryGetValue(lifetime.Node, out var current) && current == lifetime &&
        lifetime.Membership == lifetime.Node.Membership;

    private OwnedPosition TrackTreeHistory(OwnedPosition position, object[] subtree) =>
        position.TreeOwner is { } owner ? position with { TreeHistory = CaptureTreeHistory(owner, subtree.OfType<TreeNode>()) } : position;

    private TreeCollectionOwner VerifyTreeHistoryOwner(TreeCollectionHistory history, object[] expected)
    {
        var owner = history.Owner;
        if (history.Parent is { } parent)
        {
            if (!IsCurrentTreeNodeLifetime(parent)) { throw new StaleHistoryException(_retiredObjectMessage); }
            owner = owner with { ParentMembership = parent.Membership };
        }
        if (!IsCurrentTreeCollection(owner)) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (!MatchesTreeOrder(owner, expected)) { throw new StaleHistoryException("The authored tree changed outside the designer."); }
        return owner;
    }

    private OwnedPosition ValidateTreeReplay(OwnedPosition position, object? expected)
    {
        if (position.TreeHistory is not { } history || expected is not object[] order) { return position; }
        var owner = VerifyTreeHistoryOwner(history, order);
        if (ReferenceEquals(expected, position.With) && !history.Nodes.All(IsCurrentTreeNodeLifetime))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        return position with { TreeOwner = owner };
    }

    private void RememberRestoredTree(OwnedPosition position)
    {
        if (position.TreeHistory is not { } history) { return; }
        foreach (var lifetime in history.Nodes)
        {
            lifetime.Membership = lifetime.Node.Membership;
            _history.TreeNodes.AddOrUpdate(lifetime.Node, lifetime);
        }
    }

    private static int TreeReinsertionIndex(OwnedPosition position, TreeCollectionOwner owner)
    {
        var order = (object[])position.With!;
        int index = Array.FindIndex(order, entry => ReferenceEquals(entry, position.Child));
        if (index < 0) { throw new StaleHistoryException("The authored node order changed."); }
        if (index + 1 < order.Length) { return owner.Nodes.IndexOf((TreeNode)order[index + 1]); }
        if (index > 0) { return owner.Nodes.IndexOf((TreeNode)order[index - 1]) + 1; }
        return owner.Nodes.Count;
    }

    private void PlaceTreeNode(DesignCatalog.ToolboxEntry entry, object child, TreeDestination destination)
    {
        VerifyTreeDestination(destination);
        VerifyToolboxFactory(entry.Table, child);
        var owner = destination.Structure.Owner;
        if (TryInsert(owner.Instance, owner.Member, child, out var failure) is not { } position)
        {
            if (IsActive) { _status.Text = failure?.Message ?? "The destination did not retain the node."; }
            return;
        }
        VerifyToolboxFactory(entry.Table, child);
        VerifyTreeDestination(destination, inserted: true);
        _document.Add(child, entry.Table);
        RecordDeclaredValues(child, entry.Table);
        RecordInitialContent(child, entry.Table);
        FinishInsertion(position, [child]);
    }

    private void VerifyToolboxFactory(DesignTable table, object child)
    {
        var declarations = new List<DesignDeclaration>();
        ReadOwnedReplacementDeclarations(child, table, declarations);
        _writer.VerifyReplacement(_document, table, child, declarations, ReadInitialContent(child, table).ToArray(), []);
    }

    private readonly record struct TreeCollectionOwner(TreeView Tree, TreeNode? Parent, TreeNodeCollection Nodes,
        DesignMember Member, int Attachment, int ParentMembership)
    {
        public object Instance => (object?)Parent ?? Tree;
    }

    private sealed record TreeNodeSelection(object Item, TreeView Tree, int Attachment, int Membership);
    private readonly record struct TreeStructure(TreeCollectionOwner Owner, int Revision, DesignContentRelation? Saved);
    private readonly record struct TreeDestination(TreeNodeSelection Selection, TreeStructure Structure);
    private sealed record TreeCollectionHistory(TreeCollectionOwner Owner, TreeNodeLifetime? Parent, TreeNodeLifetime[] Nodes);

    private sealed class TreeNodeLifetime(TreeNode node)
    {
        public TreeNode Node { get; } = node;
        public int Membership { get; set; } = node.Membership;
    }
}
