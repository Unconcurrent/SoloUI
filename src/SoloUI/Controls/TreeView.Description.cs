namespace SoloUI.Controls;

public partial class TreeView : IControlOutline
{
    private TreeNode VisibleNode(long key)
    {
        int row = ((IControlRecords)this).IndexOfKey(key);
        return row >= 0 ? _visible[row] : throw new KeyNotFoundException();
    }

    private RecordDisclosure DisclosureOf(TreeNode node)
    {
        bool opening = node.Expansion?.RequestedView == this;
        return new(node.Membership, node.Parent?.Key, node.Depth, node.IsExpanded ? node.Children.Count : 0,
            node.IsExpanded ? node.Children.Revision : 0, node.IsExpanded,
            !node.IsExpanded && !opening && node.HasChildren, node.IsExpanded || opening);
    }

    RecordDisclosure IControlOutline.Disclosure(long key) => DisclosureOf(VisibleNode(key));

    long IControlOutline.DisclosedKey(long key, int index)
    {
        var node = VisibleNode(key);
        if (!node.IsExpanded || (uint)index >= (uint)node.Children.Count) { throw new ArgumentOutOfRangeException(nameof(index)); }
        return node.Children[index].Key;
    }

    bool IControlOutline.SetDisclosed(long key, int membership, bool expanded)
    {
        if (IsDisposingOrDisposed || Surface?.Host is not { IsRetiring: false } host ||
            ((IControlRecords)this).IndexOfKey(key) is not (>= 0 and var row)) { return false; }
        var node = _visible[row];
        var facts = DisclosureOf(node);
        var action = expanded ? ControlAction.Expand : ControlAction.Collapse;
        if (facts.Membership != membership || !(expanded ? facts.CanExpand : facts.CanCollapse) ||
            !CanPerformDescriptionAction(action, action)) { return false; }

        // End the input route while the load is pending so a second request can still collapse it.
        if (expanded) { host.Application.Boundary.Observe(ExpandAsync(node)); }
        else { Collapse(node); }
        return true;
    }
}
