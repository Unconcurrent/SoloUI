using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ContextMenu[] _menuContextCandidates = [];
    private readonly HashSet<ContextMenu> _menuContextRoots = new(ReferenceEqualityComparer.Instance);
    private bool _menuContextRefreshQueued;

    private void AddMenuContextNodes(TreeNode root, HashSet<object> visited, HashSet<object> expanded)
    {
        _menuContextCandidates = _document.Content.Where(relation => ReferenceEquals(relation.Member, _contextMenuMember))
            .Select(relation => relation.Value).OfType<ContextMenu>().Distinct().ToArray();
        _menuContextRoots.Clear();
        TreeNode? group = null;
        foreach (var context in _menuContextCandidates)
        {
            if (visited.Contains(context) || !IsReachableMenuContext(context)) { continue; }
            group ??= new TreeNode("Context menus") { HasChildren = true, IsExpanded = true };
            group.Children.Add(BuildNode(context, visited, expanded));
            _menuContextRoots.Add(context);
        }
        if (group is not null) { root.Children.Add(group); }
    }

    private bool NeedsMenuContextRefresh()
    {
        foreach (var context in _menuContextCandidates)
        {
            if (FindOwner(context) is null && IsReachableMenuContext(context) != _menuContextRoots.Contains(context)) { return true; }
        }
        return false;
    }

    private void QueueMenuContextRefresh()
    {
        if (_menuContextRefreshQueued || !IsActive) { return; }
        _menuContextRefreshQueued = true;
        _showing.Application.Dispatcher.Post(() =>
        {
            _menuContextRefreshQueued = false;
            if (!IsActive) { return; }
            var selected = _selected ?? _original;
            bool wasInTree = _objectNodes.ContainsKey(selected);
            RefreshTree();
            if (wasInTree && !_objectNodes.ContainsKey(selected)) { Select(_original); }
            else { _showing.Application.Boundary.Observe(SelectTreeNodeAsync(selected)); }
            _contextMenuRow?.RefreshInspection();
        });
    }

    private bool CanInspectMenuContext(Control referrer, ContextMenu? context) =>
        context is not null && IsActive && IsLiveAuthoringOwner(referrer) && ReferenceEquals(referrer.ContextMenu, context) &&
        ReferenceEquals(_document.Relationship(referrer, _contextMenuMember)?.Value, context) &&
        _objectNodes.ContainsKey(context) && IsLiveMenuChildOwner(context, menuStructure: true);

    private void InspectMenuContext(Control referrer, ContextMenu? context)
    {
        if (!CanInspectMenuContext(referrer, context)) { return; }
        Select(context!);
        _ = _tree.Focus();
    }
}
