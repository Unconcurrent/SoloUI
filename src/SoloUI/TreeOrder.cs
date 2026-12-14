namespace SoloUI;

/// <summary>
/// Walks a control tree in tab order, one step at a time without collections, so moving focus allocates nothing.
/// </summary>
/// <remarks>
/// Tab order is pre-order with each parent's children ordered for focus, as section 9 states: children with a
/// <see cref="Control.TabIndex"/> first, in ascending order, then the others, ties in tree order. The order is scoped per
/// parent, so a container's subtree stays together. Each step scans one parent's children for the neighbouring position.
/// </remarks>
internal static class TreeOrder
{
    /// <summary>Gets the control after <paramref name="node"/> in tab order under <paramref name="root"/>, or null at the end.</summary>
    public static Control? Next(Control node, Control root) => FirstChild(node) ?? NextAfterSubtree(node, root);

    /// <summary>Gets the first control after <paramref name="node"/>'s whole subtree, or null at the end.</summary>
    public static Control? NextAfterSubtree(Control node, Control root)
    {
        for (var current = node; current != root && current.Parent is { } parent; current = parent)
        {
            if (Sibling(parent, KeyOf(parent, current), forward: true) is { } next)
            {
                return next;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the first control after the place a child held in <paramref name="parent"/> before it was removed: its tab
    /// index and its former position <paramref name="index"/> among the children.
    /// </summary>
    public static Control? NextAfterRemoved(Control parent, int? tabIndex, int index, Control root) =>
        Sibling(parent, new TabKey(tabIndex, (2L * index) - 1), forward: true) ?? NextAfterSubtree(parent, root);

    /// <summary>Gets the control before <paramref name="node"/> in tab order under <paramref name="root"/>, or null at the start.</summary>
    public static Control? Previous(Control node, Control root)
    {
        if (node == root || node.Parent is not { } parent)
        {
            return null;
        }

        return Sibling(parent, KeyOf(parent, node), forward: false) is { } previous
            ? Deepest(previous)
            : parent == root ? null : parent;
    }

    /// <summary>
    /// Finds the first Tab stop that can hold focus from <paramref name="start"/>, inclusive, in the given direction,
    /// wrapping around once; a null start begins at the first or last control.
    /// </summary>
    public static Control? FindFocusable(Control root, Control? start, bool forward)
    {
        var first = start ?? (forward ? FirstChild(root) : Last(root));
        if (first is null)
        {
            return null;
        }

        var current = first;
        do
        {
            if (current.CanHoldFocus && current.TabStop)
            {
                return current;
            }

            current = (forward ? Next(current, root) : Previous(current, root)) ?? (forward ? FirstChild(root) : Last(root));
        }
        while (current is not null && current != first);

        return null;
    }

    private static Control? FirstChild(Control parent) => Extreme(parent, first: true);

    private static Control? Last(Control root)
    {
        var deepest = Deepest(root);
        return deepest == root ? null : deepest;
    }

    private static Control Deepest(Control control)
    {
        var current = control;
        while (Extreme(current, first: false) is { } last)
        {
            current = last;
        }

        return current;
    }

    // The child with the smallest or largest tab position.
    private static Control? Extreme(Control parent, bool first)
    {
        var children = parent.Children;
        Control? found = null;
        var foundKey = default(TabKey);
        for (var index = 0; index < children.Length; index++)
        {
            var key = new TabKey(children[index].TabIndex, 2L * index);
            if (found is null || (first ? key.CompareTo(foundKey) < 0 : key.CompareTo(foundKey) > 0))
            {
                found = children[index];
                foundKey = key;
            }
        }

        return found;
    }

    // The child whose tab position follows or precedes key most closely.
    private static Control? Sibling(Control parent, TabKey key, bool forward)
    {
        var children = parent.Children;
        Control? found = null;
        var foundKey = default(TabKey);
        for (var index = 0; index < children.Length; index++)
        {
            var candidate = new TabKey(children[index].TabIndex, 2L * index);
            var beyond = forward ? candidate.CompareTo(key) > 0 : candidate.CompareTo(key) < 0;
            var closer = found is null || (forward ? candidate.CompareTo(foundKey) < 0 : candidate.CompareTo(foundKey) > 0);
            if (beyond && closer)
            {
                found = children[index];
                foundKey = candidate;
            }
        }

        return found;
    }

    private static TabKey KeyOf(Control parent, Control child)
    {
        var children = parent.Children;
        for (var index = 0; index < children.Length; index++)
        {
            if (children[index] == child)
            {
                return new TabKey(child.TabIndex, 2L * index);
            }
        }

        return new TabKey(child.TabIndex, long.MaxValue);
    }

    // A child's tab position: set indices first, ascending, then unset ones, each tie broken by twice the tree position,
    // which leaves odd values free for the place a removed child held.
    private readonly record struct TabKey(int? TabIndex, long Position) : IComparable<TabKey>
    {
        public int CompareTo(TabKey other)
        {
            if (TabIndex.HasValue != other.TabIndex.HasValue)
            {
                return TabIndex.HasValue ? -1 : 1;
            }

            var byIndex = (TabIndex ?? 0).CompareTo(other.TabIndex ?? 0);
            return byIndex != 0 ? byIndex : Position.CompareTo(other.Position);
        }
    }
}
