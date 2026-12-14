using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private SemanticToolboxTarget? FindToolboxNodeTarget(Control hit, PointF point)
    {
        for (Control? control = hit; control is not null; control = control.Parent)
        {
            if (control is not TreeView tree) { continue; }
            var origin = tree.WindowOrigin;
            return ReadToolboxNodeTarget(tree, new(point.X - origin.X, point.Y - origin.Y), origin);
        }
        return null;
    }

    private bool IsLiveToolboxTreeOwner(object owner)
    {
        while (_document.IsIncluded(owner))
        {
            if (ReferenceEquals(owner, _original)) { return true; }
            var parent = owner switch
            {
                TreeNode node => (object?)node.Parent ?? node.Tree,
                Control control => control.Parent,
                _ => null,
            };
            if (parent is null || !ReferenceEquals(parent, _document.AuthoredParent(owner))) { return false; }
            owner = parent;
        }
        return false;
    }
    private string? ReadToolboxTreeCaption(ToolboxCard card) =>
        ReferenceEquals(card.Entry.Table, TreeNode.DesignInfo) && _catalog.ReadToolboxPreview(card.Entry.Table) is null &&
        card.Example?.Root is TreeView { Nodes.Count: 1 } sample && sample.Nodes[0].Children.Count == 0
            ? sample.Nodes[0].Text : null;

    private ToolboxTreePaint? ReadToolboxTreePaint(ToolboxCard card, SemanticToolboxTarget? target)
    {
        if (target is not { TreeRows: { } rows } proposal || ReadToolboxTreeCaption(card) is not { Length: > 0 } caption)
        {
            return null;
        }
        var tree = proposal.Owner as TreeView ?? (proposal.Owner as TreeNode)?.Tree;
        return tree is null ? null : new(tree, rows, caption);
    }

    private bool PresentToolboxTree(ToolboxCard card, SemanticToolboxTarget? target)
    {
        var paint = ReadToolboxTreePaint(card, target);
        _surface?.PresentToolboxTree(paint);
        return paint.HasValue;
    }

    private bool PlaceToolboxTreeNode(ToolboxCard card, SemanticToolboxTarget target, Func<bool> currentTarget, Func<bool> currentPress)
    {
        if (ReadToolboxTreePaint(card, target) is not { } paint)
        {
            _status.Text = DescribeToolboxTreeRefusal(target);
            return false;
        }
        if (!currentTarget() || ReadTreeCollectionOwner(target.Owner, target.Member) is not { } owner) { return false; }

        var table = card.Entry.Table;
        var child = new TreeNode(paint.Caption);
        var insertion = new ToolboxTreeInsertion(owner, child);
        Exception? refusal;
        try
        {
            VerifyToolboxFactory(table, child);
            if (!currentTarget()) { return false; }

            var selection = paint.Tree.ReadToolboxSelection(paint.Rows.Index);
            if (TryInsert(target.Owner, target.Member, child, out refusal) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                if (!currentPress()) { throw new OwnedChildStructureChangedException(); }
                VerifyPlacedToolboxTree(paint, insertion, position, selection);
                VerifyToolboxFactory(table, child);
                PublishPlacedInstance(position, child, table);
                return true;
            }
        }
        catch (InvalidOperationException failure)
        {
            refusal = failure;
        }
        RefuseToolboxTreeNode(insertion, refusal);
        return false;
    }

    private void VerifyPlacedToolboxTree(ToolboxTreePaint paint, ToolboxTreeInsertion insertion, OwnedPosition position,
        (TreeNode? Focus, bool Keyboard, ItemRange[] Ranges) selection)
    {
        var tree = paint.Tree;
        if (position.TreeOwner != insertion.Owner || !IsCurrentTreeCollection(insertion.Owner) || !insertion.IsPristine ||
            !tree.MatchesToolboxInsertion(paint.Rows, insertion.Node) ||
            tree.FocusedNode != selection.Focus || tree.HasKeyboardFocus != selection.Keyboard ||
            !tree.SelectedRanges.SequenceEqual(selection.Ranges))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void RefuseToolboxTreeNode(ToolboxTreeInsertion insertion, Exception? refusal)
    {
        var (owner, node) = insertion;
        var cleanup = default(CleanupFailures);
        if (_document.Find(node) is null && IsCurrentTreeCollection(owner) && insertion.IsPristine &&
            node.Membership == 1 && node.Tree == owner.Tree && ReferenceEquals(node.Parent, owner.Parent) &&
            owner.Tree.FocusedNode != node && !owner.Tree.IsSelectedToolboxNode(node))
        {
            cleanup.Capture(insertion, static entry => entry.Owner.Nodes.Remove(entry.Node));
        }
        if (IsActive) { _status.Text = refusal?.Message ?? "The tree did not retain the inserted node."; }
        cleanup.ThrowIfAny();
    }

    private readonly record struct ToolboxTreeInsertion(TreeCollectionOwner Owner, TreeNode Node)
    {
        internal bool IsPristine => Node.StateRevision == 0 && Node.Children.Revision == 0 && Node.Expansion is null;
    }

    private static string DescribeToolboxTreeRefusal(SemanticToolboxTarget target) => target.Owner switch
    {
        TreeNode { HasChildren: true, IsExpanded: false } => "Expand this branch before placing a child.",
        TreeNode { Children.Count: 0 } => "Use keyboard placement to add the first child.",
        _ => "Choose a tree position with room to show the new row.",
    };
}
