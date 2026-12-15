using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Design: TreeView.
// Look: ListView rows, indented Indent per level from a start of FieldPadding. An IconSize column holds a
//   SmallIconSize chevron-down when expanded or chevron-right when collapsed, MutedForeground, empty for leaves; then
//   a SmallIconSize icon, then the text SpacingUnit after it; an optional count or detail at the end in SmallFont
//   MutedForeground. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Right expands, or moves to the first child; Left collapses, or moves to the parent; Enter activates;
//   the chevron uses the hand cursor and toggles without changing selection; double click toggles a parent. Expanding requests
//   children and shows the chevron until they arrive; no loading animation.
/// <summary>A painted tree of <see cref="TreeNode"/> rows with children requested on expand (section 20).</summary>
/// <remarks>
/// Expanding a node whose children are not loaded raises <see cref="Expanding"/>, whose handlers may load them, one
/// load per node at a time. A successful load publishes staged children even after a membership change. The current
/// membership's latest expand or collapse request determines whether to show them.
/// Only visible rows are painted.
/// </remarks>
public partial class TreeView : ItemView
{
    private readonly VisibleNodes _visible = new();
    private HandlerList<TreeNodeEventArgs> _expandingHandlers;

    /// <summary>Creates an empty tree.</summary>
    public TreeView() => Nodes = new TreeNodeCollection(this);

    /// <summary>Occurs before an unloaded node expands. Stage the loaded children on the event arguments.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the tree was disposed.</exception>
    public event UIHandler<TreeNodeEventArgs>? Expanding
    {
        add
        {
            ThrowIfTerminal();
            _expandingHandlers.Add(value);
        }

        remove => _expandingHandlers.Remove(value);
    }

    /// <summary>Gets the root nodes.</summary>
    public TreeNodeCollection Nodes { get; }

    /// <summary>Gets the focused node, or null.</summary>
    public TreeNode? FocusedNode => FocusedIndex >= 0 ? _visible[FocusedIndex] : null;

    internal TreeNode ContextMenuNode(int index) => _visible[index];

    internal (TreeNode? Node, int Index, RectangleF Cue)? ReadToolboxRow(PointF point)
    {
        if (IsLayoutDirty || !RowArea.Contains(point)) { return null; }
        int index = RowAt(point);
        if (index >= 0) { return (_visible[index], index, RectangleF.Intersect(RowArea, RowBounds(index))); }

        float top = _visible.Count == 0 ? RowArea.Top : Math.Max(RowArea.Top, RowBounds(_visible.Count - 1).Bottom);
        return point.Y >= top ? (null, _visible.Count, RectangleF.FromLTRB(RowArea.Left, top, RowArea.Right, RowArea.Bottom)) : null;
    }

    private protected override ItemSource? Source => _visible;

    /// <summary>Gets the node shown in row <paramref name="index"/>.</summary>
    /// <param name="index">The row.</param>
    /// <returns>The node.</returns>
    public TreeNode NodeAt(int index) => _visible[index];

    /// <summary>Gets the row showing <paramref name="node"/>, or -1 when it is not visible.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The row, or -1.</returns>
    public int IndexOf(TreeNode node) => _visible.IndexOf(node);

    /// <summary>
    /// Expands <paramref name="node"/>: when its children are not loaded, raises <see cref="Expanding"/> first and shows
    /// them once it completes.
    /// </summary>
    /// <param name="node">A node of this tree.</param>
    /// <returns>A task completing when the node shows its children, or did not expand.</returns>
    /// <exception cref="ObjectDisposedException">The tree is disposed.</exception>
    public ValueTask ExpandAsync(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (node.Tree != this || node.IsExpanded)
        {
            return default;
        }

        if (node.Expansion is { } pending)
        {
            pending.RequestedView = this;
            return new(pending.Completion);
        }

        if (!node.ChildrenLoaded && node.HasChildren)
        {
            var expansion = new TreeExpansion(this);
            node.Expansion = expansion;
            expansion.Start(LoadChildrenAsync(node, expansion).AsTask());
            return new(expansion.Completion);
        }

        Show(node);
        return default;
    }

    private async ValueTask LoadChildrenAsync(TreeNode node, TreeExpansion expansion)
    {
        var args = new TreeNodeEventArgs(node);
        try
        {
            await RaiseExpandingAsync(args);
            if (args.StagedChildren is { } children)
            {
                node.Children.AddLoadedChildren(children);
            }

            node.ChildrenLoaded = true;
        }
        finally
        {
            args.Seal();
            node.Expansion = null;
        }

        if (node.Tree is { } owner)
        {
            if (expansion.RequestedView == owner) { owner.Show(node); }
            else { owner.NodeChanged(node); }
        }
    }

    /// <summary>Collapses <paramref name="node"/>, hiding its descendants; a selection inside moves to the node.</summary>
    /// <param name="node">A node of this tree.</param>
    /// <exception cref="ObjectDisposedException">The tree is disposed.</exception>
    public void Collapse(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (node.Tree != this)
        {
            return;
        }

        if (node.Expansion is { } expansion)
        {
            expansion.RequestedView = null;
            return;
        }

        if (!node.IsExpanded)
        {
            return;
        }

        var row = _visible.IndexOf(node);
        var hidden = VisibleDescendants(node);
        var focusInside = row >= 0 && FocusedIndex > row && FocusedIndex <= row + hidden;
        node.IsExpanded = false;
        if (row >= 0)
        {
            _visible.RemoveRange(row + 1, hidden);
            _visible.Changed(row);
            if (focusInside && node.Tree == this && !node.IsExpanded && _visible.IndexOf(node) is var focusedRow and >= 0)
            {
                Select(focusedRow);
            }
        }
        NotifyNodeStateChanged();
    }

    /// <summary>Runs when a node whose children are not loaded expands, before the <see cref="Expanding"/> handlers.</summary>
    /// <param name="e">The node.</param>
    /// <returns>A task completing when the children are loaded.</returns>
    protected virtual ValueTask OnExpanding(TreeNodeEventArgs e) => default;

    private protected override void PrepareRow(Rows rows, Theme theme, int index, RectangleF row, Color foreground)
    {
        var node = _visible[index];
        PrepareTreeRow(rows, theme, node, CachedText(index), node.Depth, row, foreground);
    }

    internal void PrepareResizeRow(Rows rows, Theme theme, int index, RectangleF row, Color color)
    {
        var node = _visible[index];
        PrepareTreeRow(rows, theme, node, node.Text, node.Depth, row, color);
    }

    private static void PrepareTreeRow(Rows rows, Theme theme, TreeNode? node, string? text, int depth, RectangleF row, Color foreground)
    {
        var metrics = theme.Metrics;
        var chevron = ChevronBounds(depth, row, metrics);
        if (node is { HasChildren: true })
        {
            var glyph = node.IsExpanded ? "\u25BE" : "\u25B8";
            rows.AddText(glyph, chevron, theme.MutedForeground, Alignment.Center, null, TextTrimming.None);
        }

        var left = chevron.Right + metrics.SpacingUnit;
        if (node?.Icon is not null) { left += metrics.SmallIconSize + metrics.IconGap; }
        var area = new RectangleF(left, row.Y, MathF.Max(0, row.Right - left - metrics.FieldPadding), row.Height);
        if (area.Width <= 0)
        {
            return;
        }

        // The detail keeps its width at the end of the row; the label takes what is left and trims there.
        if (node?.Detail is { Length: > 0 } detail)
        {
            float taken = rows.AddText(detail, area, theme.MutedForeground, Alignment.End, theme.SmallFont, TextTrimming.None);
            area.Width = MathF.Max(0, area.Width - taken - metrics.SpacingUnit);
        }

        if (text is { Length: > 0 } label)
        {
            rows.AddText(label, area, foreground, Alignment.Start);
        }
    }

    private protected override PreparedRowMarks.Artwork? PrepareRowArtwork(Theme theme, int index, in RectangleF row)
    {
        var node = _visible[index];
        if (node.Icon is not { } icon) { return null; }
        var metrics = theme.Metrics;
        var x = ChevronBounds(node, row, metrics).Right + metrics.SpacingUnit;
        var size = metrics.SmallIconSize;
        return new(icon, new RectangleF(x, row.Y + ((row.Height - size) / 2), size, size));
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var point = e.GetPosition(this);
        var index = RowAt(point);
        if (index >= 0 && e.Button == PointerButton.Left && _visible[index] is { HasChildren: true } node)
        {
            // Clicking the chevron toggles without changing the selection; a double click on a parent toggles it.
            if (e.ClickCount >= 2 || HitsExpander(node, index, point))
            {
                e.Handled = true;
                return Toggle(node);
            }
        }

        return base.OnPointerDown(e);
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint)
    {
        if (Cursor is { } cursor) { return cursor; }
        int row = RowAt(localPoint);
        return row >= 0 && IsItemTapCommand(row, localPoint) ? Input.Cursor.Hand : null;
    }

    private protected override bool IsItemTapCommand(int row, PointF point) =>
        _visible[row] is { HasChildren: true } node && HitsExpander(node, row, point);

    private protected override void InvokeItemTapCommand(int row)
    {
        if (Surface?.Host is { } host) { host.Application.Boundary.Observe(Toggle(_visible[row])); }
    }

    private bool HitsExpander(TreeNode node, int row, PointF point) =>
        ChevronBounds(node, RowBounds(row), EffectiveTheme.Metrics).Contains(point);

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (FocusedNode is { } node && e.Modifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Right)
            {
                // Right expands, or moves to the first child.
                e.Handled = true;
                if (node.HasChildren && !node.IsExpanded)
                {
                    return ExpandAsync(node);
                }

                if (node.IsExpanded && node.Children.Count > 0)
                {
                    Select(FocusedIndex + 1);
                }

                return default;
            }

            if (e.Key == Key.Left)
            {
                // Left collapses, or moves to the parent.
                e.Handled = true;
                if (node.IsExpanded)
                {
                    Collapse(node);
                }
                else if (node.Parent is { } parent && _visible.IndexOf(parent) is var row and >= 0)
                {
                    Select(row);
                }

                return default;
            }
        }

        return base.OnKeyDown(e);
    }

    /// <summary>Ends every expansion and lets go of the nodes, which may join another tree, as the tree's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        foreach (var root in Nodes)
        {
            Release(root);
        }

        Nodes.ReleaseAll();
        _expandingHandlers = default;
        return base.ReleaseFrameworkState();
    }

    /// <summary>Shows a node added under an expanded, visible parent, or as a root.</summary>
    internal void NodeInserted(TreeNode node)
    {
        SetTree(node, this);
        var parent = node.Parent;
        if (parent is not null && (!parent.IsExpanded || _visible.IndexOf(parent) < 0))
        {
            NodeChanged(parent);
            return;
        }

        var siblings = parent?.Children ?? Nodes;
        var row = parent is null ? 0 : _visible.IndexOf(parent) + 1;
        foreach (var sibling in siblings)
        {
            if (sibling == node)
            {
                break;
            }

            row += 1 + VisibleDescendants(sibling);
        }

        var shown = new List<TreeNode> { node };
        AppendVisibleChildren(node, shown);
        _visible.Insert(row, shown);
        NotifyNodeStateChanged();
    }

    /// <summary>Gets the rows a node shows, itself and its visible descendants, or -1 when it is not visible.</summary>
    internal (int Row, int Count) VisibleSpan(TreeNode node) =>
        _visible.IndexOf(node) is var row and >= 0 ? (row, 1 + VisibleDescendants(node)) : (-1, 0);

    /// <summary>
    /// Finishes a removal the model already made: the node and its descendants leave the tree and their expansions end, then
    /// the rows they showed go, and the parent's chevron repaints.
    /// </summary>
    internal void NodeRemoved(TreeNode node, (int Row, int Count) span, TreeNode? parent)
    {
        Release(node);
        if (span.Row >= 0 && span.Row + span.Count <= _visible.Count)
        {
            _visible.RemoveRange(span.Row, span.Count);
        }

        if (parent is { } owner && owner.Tree == this)
        {
            NodeChanged(owner);
        }
        else { NotifyNodeStateChanged(); }
    }

    /// <summary>Repaints a visible node whose text, detail or children changed.</summary>
    internal void NodeChanged(TreeNode node)
    {
        if (_visible.IndexOf(node) is var row and >= 0)
        {
            _visible.Changed(row);
        }
        // The inspector can be showing this node even when its original row is behind a collapsed ancestor.
        NotifyNodeStateChanged();
    }

    private void NotifyNodeStateChanged() => Window?.ActiveDesignSurface?.TreeNodeStateChanged?.Invoke(this);

    internal static void SetTree(TreeNode node, TreeView? tree)
    {
        node.Tree = tree;
        foreach (var child in node.Children)
        {
            SetTree(child, tree);
        }
    }

    // A node leaving the tree retires its membership's intent while its owned load settles.
    private static void Release(TreeNode node)
    {
        node.Tree = null;
        if (node.Expansion is { } expansion) { expansion.RequestedView = null; }
        foreach (var child in node.Children)
        {
            Release(child);
        }
    }

    private ValueTask RaiseExpandingAsync(TreeNodeEventArgs e)
    {
        var hook = OnExpanding(e);
        if (!hook.IsCompletedSuccessfully)
        {
            return RaiseExpandingAfterAsync(hook, e);
        }

        _ = hook.AsTask();
        return _expandingHandlers.RaiseAsync(this, e);
    }

    private async ValueTask RaiseExpandingAfterAsync(ValueTask hook, TreeNodeEventArgs e)
    {
        await hook;
        await _expandingHandlers.RaiseAsync(this, e);
    }

    // Shows an expanded node's children below it.
    private void Show(TreeNode node)
    {
        node.IsExpanded = true;
        if (_visible.IndexOf(node) is var row and >= 0)
        {
            var shown = new List<TreeNode>();
            AppendVisibleChildren(node, shown);
            _visible.Insert(row + 1, shown);
            NodeChanged(node);
        }
        else { NotifyNodeStateChanged(); }
    }

    // Rows below an expanded node: its children, and theirs while expanded.
    private static int VisibleDescendants(TreeNode node)
    {
        if (!node.IsExpanded)
        {
            return 0;
        }

        var count = 0;
        foreach (var child in node.Children)
        {
            count += 1 + VisibleDescendants(child);
        }

        return count;
    }

    private static void AppendVisibleChildren(TreeNode node, List<TreeNode> shown)
    {
        if (!node.IsExpanded)
        {
            return;
        }

        foreach (var child in node.Children)
        {
            shown.Add(child);
            AppendVisibleChildren(child, shown);
        }
    }

    // The chevron column: after the field padding and the node's indent, IconSize wide.
    private static RectangleF ChevronBounds(TreeNode node, RectangleF row, ThemeMetrics metrics) =>
        ChevronBounds(node.Depth, row, metrics);

    private static RectangleF ChevronBounds(int depth, RectangleF row, ThemeMetrics metrics) =>
        new(row.X + metrics.FieldPadding + (depth * metrics.Indent), row.Y, metrics.IconSize, row.Height);

    private ValueTask Toggle(TreeNode node)
    {
        if (node.IsExpanded)
        {
            Collapse(node);
            return default;
        }

        return ExpandAsync(node);
    }
}
