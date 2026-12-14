using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly TreeView _tree = new() { Dock = Edges.Top, Size = new SizeF(0, 120) };
    private readonly Dictionary<TreeNode, object> _treeObjects = [];
    private readonly Dictionary<object, TreeNode> _objectNodes = new(ReferenceEqualityComparer.Instance);
    private object? _selected;
    private int _syncingTree;

    private TreeView BuildTree()
    {
        _tree.SelectionChanged += (_, _) =>
        {
            if (_syncingTree == 0 && _tree.FocusedNode is { } node && _treeObjects.TryGetValue(node, out var value))
            {
                if (!SelectFromUser(value) && _selected is { } current) { return SelectTreeNodeAsync(current); }
            }
            return default;
        };
        return _tree;
    }

    private void RefreshTree()
    {
        _syncingTree++;
        try
        {
            var expanded = _objectNodes.Where(static pair => pair.Value.IsExpanded).Select(static pair => pair.Key)
                .ToHashSet(ReferenceEqualityComparer.Instance);
            _treeObjects.Clear();
            _objectNodes.Clear();
            if (_tree.Nodes.Count > 0) { _tree.Nodes.Remove(_tree.Nodes[0]); }
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var root = BuildNode(_original, visited, expanded);
            AddMenuContextNodes(root, visited, expanded);
            root.HasChildren = root.Children.Count != 0;
            _tree.Nodes.Add(root);
        }
        finally { _syncingTree--; }
        RefreshInspectorSelector();
    }

    private TreeNode BuildNode(object instance, HashSet<object> visited, HashSet<object> expanded)
    {
        var item = _document.Find(instance);
        var node = new TreeNode(DisplayName(instance));
        _treeObjects.Add(node, instance);
        _objectNodes.Add(instance, node);
        if (visited.Add(instance) && (item?.Table ?? (instance as Control)?.Design) is { } table)
        {
            foreach (var child in LiveChildren(instance, table))
            {
                if (!visited.Contains(child)) { node.Children.Add(BuildNode(child, visited, expanded)); }
            }
        }
        node.HasChildren = node.Children.Count != 0;
        node.IsExpanded = node.HasChildren && expanded.Contains(instance);
        return node;
    }

    private static IEnumerable<object> LiveChildren(object instance, DesignTable? table)
    {
        for (; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is IDesignItems items)
                {
                    int count = items.Count(instance);
                    for (int index = 0; index < count; index++)
                    {
                        if (items.ReadAt(instance, index) is { } child) { yield return child; }
                    }
                }
                else if (member is IDesignContent { Kind: DesignContentKind.Slot } slot && slot.Read(instance) is { } child)
                {
                    yield return child;
                }
            }
        }
    }

    private static string DisplayName(object instance) => instance switch
    {
        Control { Name.Length: > 0 } control => control.Name,
        Window window => window.Title.Length > 0 ? window.Title : "Window",
        MenuItem { Text.Length: > 0 } item => item.Text,
        TreeNode { Text.Length: > 0 } node => node.Text,
        _ => instance.GetType().Name,
    };

    private bool HasExternalReference(object[] removed) =>
        _document.Content.Any(relation => relation.Member is IDesignContent { Kind: DesignContentKind.Reference } &&
            !removed.Contains(relation.Instance, ReferenceEqualityComparer.Instance) && _document.IsIncluded(relation.Instance) &&
            relation.Value is { } target && removed.Contains(target, ReferenceEqualityComparer.Instance));

    private IEnumerable<object> OwnedSubtree(object owner)
    {
        yield return owner;
        foreach (var relation in _document.Content.Where(record => record.Instance == owner))
        {
            var children = relation.Member switch
            {
                IDesignItems => relation.Value as IEnumerable<object> ?? [],
                IDesignContent { Kind: DesignContentKind.Slot } when relation.Value is { } child => [child],
                _ => [],
            };
            foreach (var child in children)
            {
                foreach (var item in OwnedSubtree(child)) { yield return item; }
            }
        }
    }

    private void RefreshSelectionName(object instance)
    {
        var name = DisplayName(instance);
        if (_objectNodes.TryGetValue(instance, out var node) && node.Text != name)
        {
            node.Text = name;
            RefreshInspectorSelector();
        }
        else if (ReferenceEquals(_selected, instance)) { SyncInspectorSelection(); }
    }

    private async ValueTask SelectTreeNodeAsync(object selected)
    {
        if (!_objectNodes.TryGetValue(selected, out var node)) { return; }
        var ancestors = new Stack<TreeNode>();
        for (var parent = node.Parent; parent is not null; parent = parent.Parent) { ancestors.Push(parent); }
        // Expansion can publish the former focused row before the requested row is visible.
        _syncingTree++;
        try
        {
            while (ancestors.TryPop(out var ancestor))
            {
                await _tree.ExpandAsync(ancestor);
                if (!IsActive || !ReferenceEquals(_selected, selected) || _objectNodes.GetValueOrDefault(selected) != node) { return; }
            }
            if (_tree.IndexOf(node) is var index and >= 0)
            {
                _tree.Select(index);
                _tree.ScrollIntoView(index);
            }
        }
        finally { _syncingTree--; }
    }
}
