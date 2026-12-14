namespace SoloUI.Controls;

/// <content>The owned roots and load event of a tree view.</content>
public partial class TreeView
{
    /// <summary>Gets the tree's own design declarations.</summary>
    public static new DesignTable<TreeView> DesignInfo { get; } = DesignTable.Extend<TreeView>(
            ItemView.DesignInfo, static () => new TreeView())
        .Collection<TreeNode>(nameof(Nodes), static tree => tree.Nodes,
            static (tree, index, node) => tree.Nodes.Insert(index, node),
            static (tree, index) => tree.Nodes.Remove(tree.Nodes[index]))
        .Event<TreeNodeEventArgs>(nameof(Expanding), static (tree, handler) => tree.Expanding += handler,
            static (tree, handler) => tree.Expanding -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;
}
