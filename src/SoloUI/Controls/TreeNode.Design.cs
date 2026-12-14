namespace SoloUI.Controls;

/// <content>The declarations and owned children of a tree node.</content>
public partial class TreeNode
{
    /// <summary>Gets the model's own design declarations.</summary>
    public static DesignTable<TreeNode> DesignInfo { get; } = DesignTable.Extend<TreeNode>(null, static () => new TreeNode())
        .Value(nameof(Text), static node => node.Text, static (node, value) => node.Text = value,
            static (TreeNode node, out string value) => (value = node.Text) == node._text,
            static node => node.ResetText(), CodeWriters.StringLiteral)
        .Value(nameof(Detail), static node => node.Detail, static (node, value) => node.Detail = value,
            static (TreeNode node, out string? value) => (value = node._detail) is not null,
            static node => node.Detail = null,
            static (context, value) => value is null ? "null" : CodeWriters.StringLiteral(context, value))
        .Value(nameof(HasChildren), static node => node.HasChildren, static (node, value) => node.HasChildren = value,
            static (TreeNode node, out bool value) => (value = node._hasChildren.GetValueOrDefault()) == node._hasChildren,
            static node => node.ResetHasChildren(), CodeWriters.Boolean)
        .Reference(nameof(Icon), static node => node.Icon, static (node, value) => node.Icon = value)
        .Collection<TreeNode>(nameof(Children), static node => node.Children,
            static (node, index, child) => node.Children.Insert(index, child),
            static (node, index) => node.Children.Remove(node.Children[index]))
        .CodeOnly(nameof(ChildrenLoaded), "The node's data loader controls whether its children are available.")
        .Build();

    /// <summary>Gets the design metadata for this node.</summary>
    public virtual DesignTable Design => DesignInfo;

    /// <summary>Clears the text declaration.</summary>
    public void ResetText()
    {
        _text = null;
        Tree?.NodeChanged(this);
    }

    /// <summary>Clears the hint while retaining actual child membership.</summary>
    public void ResetHasChildren()
    {
        _ = SetHasChildrenHint(null);
        Tree?.NodeChanged(this);
    }
}
