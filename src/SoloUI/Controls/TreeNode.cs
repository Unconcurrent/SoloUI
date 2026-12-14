using System.Collections;
using SoloUI.Drawing;

namespace SoloUI.Controls;

/// <summary>One node of a <see cref="TreeView"/>: its text, an optional detail, and children that may arrive later.</summary>
public partial class TreeNode
{
    private static long _nextKey;
    private string? _text;
    private string? _detail;
    private bool? _hasChildren;
    private bool _childrenLoaded;
    private bool _expanded;
    private Icon? _icon;

    internal int StateRevision { get; private set; }

    /// <summary>Creates a node with no text declaration.</summary>
    public TreeNode()
    {
        Children = new TreeNodeCollection(this);
        Key = Interlocked.Increment(ref _nextKey);
    }

    /// <summary>Creates a node.</summary>
    /// <param name="text">The text shown.</param>
    public TreeNode(string text) : this()
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
    }

    /// <summary>Gets or sets the text shown.</summary>
    /// <exception cref="ArgumentNullException">Set to null.</exception>
    public string Text
    {
        get => _text ?? string.Empty;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_text != value)
            {
                _text = value;
                StateRevision++;
                Tree?.NodeChanged(this);
            }
        }
    }

    /// <summary>Gets or sets an optional count or detail shown at the end of the row, or null.</summary>
    public string? Detail
    {
        get => _detail;
        set
        {
            if (_detail != value)
            {
                _detail = value;
                StateRevision++;
                if (Tree is { } tree)
                {
                    tree.NodeChanged(this);
                    tree.Window?.ActiveDesignSurface?.HostedTextChanged?.Invoke(this);
                }
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the node has children, shown with a chevron before they are loaded; adding a child sets it.
    /// </summary>
    public bool HasChildren
    {
        get => _hasChildren == true || Children.Count > 0;
        set
        {
            if (SetHasChildrenHint(value)) { Tree?.NodeChanged(this); }
        }
    }

    internal bool? HasChildrenHint => _hasChildren;
    internal int HasChildrenRevision { get; private set; }

    private bool SetHasChildrenHint(bool? value)
    {
        if (_hasChildren == value) { return false; }
        _hasChildren = value;
        HasChildrenRevision++;
        StateRevision++;
        return true;
    }

    /// <summary>Gets or sets optional artwork displayed next to the node's text.</summary>
    public Icon? Icon
    {
        get => _icon;
        set
        {
            if (_icon != value)
            {
                _icon = value;
                StateRevision++;
                Tree?.NodeChanged(this);
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the node's children are loaded, so expanding it shows them without raising
    /// <see cref="TreeView.Expanding"/>. A node with children counts as loaded; an expansion whose handlers completed
    /// marks it loaded. Set it to false, after clearing the children, to have the next expansion ask again.
    /// </summary>
    public bool ChildrenLoaded
    {
        get => _childrenLoaded || Children.Count > 0;
        set
        {
            if (_childrenLoaded == value) { return; }
            _childrenLoaded = value;
            StateRevision++;
        }
    }

    /// <summary>Gets the child nodes.</summary>
    public TreeNodeCollection Children { get; }

    /// <summary>Gets the parent node, or null for a root.</summary>
    public TreeNode? Parent { get; internal set; }

    /// <summary>Gets whether the node shows its children.</summary>
    public bool IsExpanded
    {
        get => _expanded;
        internal set
        {
            if (_expanded == value) { return; }
            _expanded = value;
            StateRevision++;
        }
    }

    /// <summary>Gets the tree showing the node, or null.</summary>
    internal TreeView? Tree
    {
        get => _tree;
        set
        {
            if (_tree == value) { return; }
            _tree = value;
            Membership++;
        }
    }

    private TreeView? _tree;
    internal int Membership { get; private set; }

    /// <summary>Gets this node's single load, including while it is detached or in a different tree.</summary>
    internal TreeExpansion? Expansion { get; set; }

    /// <summary>Gets the node's stable identity, which the tree keeps selections by.</summary>
    internal long Key { get; }

    /// <summary>Gets the node's depth: 0 for a root.</summary>
    internal int Depth => Parent is { } parent ? parent.Depth + 1 : 0;
}

/// <summary>The children of a <see cref="TreeNode"/>, or the roots of a <see cref="TreeView"/>.</summary>
public sealed class TreeNodeCollection : IReadOnlyList<TreeNode>
{
    private readonly List<TreeNode> _nodes = [];
    private readonly TreeNode? _owner;
    private readonly TreeView? _tree;

    internal TreeNodeCollection(TreeNode owner) => _owner = owner;

    internal TreeNodeCollection(TreeView tree) => _tree = tree;

    /// <summary>Gets the number of nodes.</summary>
    public int Count => _nodes.Count;

    /// <summary>Gets the node at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <returns>The node.</returns>
    public TreeNode this[int index] => _nodes[index];

    private TreeView? Tree => _tree ?? _owner?.Tree;

    internal int Revision { get; private set; }

    /// <summary>Adds <paramref name="node"/> as the last node.</summary>
    /// <param name="node">A node without a parent or tree.</param>
    /// <exception cref="InvalidOperationException">The node already belongs to a tree or a parent.</exception>
    public void Add(TreeNode node) => Insert(_nodes.Count, node);

    /// <summary>Inserts <paramref name="node"/> at <paramref name="index"/>.</summary>
    /// <param name="index">The position, from 0 to <see cref="Count"/>.</param>
    /// <param name="node">A node without a parent or tree.</param>
    /// <exception cref="InvalidOperationException">The node already belongs to a tree or a parent.</exception>
    public void Insert(int index, TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, _nodes.Count);
        if (node.Parent is not null || node.Tree is not null || IsAncestorOrSelf(node))
        {
            throw new InvalidOperationException("The node already belongs to a tree or a parent.");
        }

        if (Tree is { } tree)
        {
            ObjectDisposedException.ThrowIf(tree.IsDisposingOrDisposed, tree);
        }

        // The model changes first; the tree's rows, and the callbacks they run, see it complete.
        _nodes.Insert(index, node);
        Revision++;
        node.Parent = _owner;
        Tree?.NodeInserted(node);
    }

    /// <summary>Removes <paramref name="node"/> and its descendants from the tree.</summary>
    /// <param name="node">The node to remove.</param>
    /// <returns>True when the collection had it.</returns>
    public bool Remove(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        int index = IndexOf(node);
        if (index < 0)
        {
            return false;
        }

        // The rows it shows are measured first, the model changes, and only then are the tree's rows told, so callbacks they
        // run, such as SelectionChanged, see the node gone, and a node they add back is a new membership left alone.
        var tree = Tree;
        var span = tree?.VisibleSpan(node) ?? (-1, 0);
        _nodes.RemoveAt(index);
        Revision++;
        node.Parent = null;
        tree?.NodeRemoved(node, span, _owner);
        return true;
    }

    /// <summary>Lets go of every node, as a disposed tree does with its roots, so they may join another tree.</summary>
    internal void ReleaseAll()
    {
        foreach (var node in _nodes)
        {
            node.Parent = null;
        }

        if (_nodes.Count != 0) { Revision++; }
        _nodes.Clear();
    }

    internal void AddLoadedChildren(List<TreeNode> children)
    {
        var unique = new HashSet<TreeNode>(ReferenceEqualityComparer.Instance);
        foreach (var child in children)
        {
            if (!unique.Add(child) || child.Parent is not null || child.Tree is not null || IsAncestorOrSelf(child))
            {
                throw new InvalidOperationException("The loaded child batch contains a node that cannot be adopted.");
            }
        }

        _nodes.AddRange(children);
        if (children.Count != 0) { Revision++; }
        var tree = Tree;
        foreach (var child in children)
        {
            child.Parent = _owner;
            TreeView.SetTree(child, tree);
        }
    }

    /// <summary>Gets the position of <paramref name="node"/>, or -1.</summary>
    /// <param name="node">The node to look for.</param>
    /// <returns>Its position.</returns>
    public int IndexOf(TreeNode node)
    {
        for (int index = 0; index < _nodes.Count; index++)
        {
            if (ReferenceEquals(_nodes[index], node)) { return index; }
        }
        return -1;
    }

    internal bool SwapAttachedSiblings(TreeNode first, TreeNode second)
    {
        if (Tree is not { IsDisposingOrDisposed: false } tree || first.Tree != tree || second.Tree != tree)
        {
            return false;
        }

        int left = IndexOf(first);
        int right = IndexOf(second);
        if (left < 0 || right < 0 || left == right) { return false; }
        if (left > right) { (left, right, first, second) = (right, left, second, first); }

        (_nodes[left], _nodes[right]) = (_nodes[right], _nodes[left]);
        Revision++;
        tree.SiblingSpansSwapped(first, second);
        return true;
    }

    /// <inheritdoc/>
    public IEnumerator<TreeNode> GetEnumerator() => _nodes.GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private bool IsAncestorOrSelf(TreeNode node)
    {
        for (var current = _owner; current is not null; current = current.Parent)
        {
            if (current == node)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>One node-owned load with the current membership's intent to show it.</summary>
internal sealed class TreeExpansion(TreeView view)
{
    private readonly TaskCompletionSource<Task> _start = new();
    private Task? _completion;

    internal TreeView? RequestedView { get; set; } = view;

    internal Task Completion => _completion ??= _start.Task.Unwrap();

    internal void Start(Task completion) => _start.SetResult(completion);
}
