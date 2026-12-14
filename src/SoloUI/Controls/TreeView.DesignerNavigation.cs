using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class TreeView
{
    internal bool ReadDesignTreeRow(PointF point, out TreeNode? node, out bool disclosure)
    {
        int row = RowArea.Contains(point) ? RowAt(point) : -1;
        node = row >= 0 ? _visible[row] : null;
        disclosure = node is { HasChildren: true } && HitsExpander(node, row, point);
        return node is not null;
    }

    internal RectangleF DesignTreeRowBounds(TreeNode node)
    {
        int row = _visible.IndexOf(node);
        return row >= 0 ? RectangleF.Intersect(RowBounds(row), RowArea) : RectangleF.Empty;
    }

    internal bool IsDesignTreeRowVisible(TreeNode node) =>
        DesignTreeRowBounds(node) is { Width: > 0, Height: > 0 };

    internal ValueTask DesignToggleBranch(TreeNode node) => Toggle(node);

    internal static TreeNode? DesignTreeStep(TreeNode node, Key key)
    {
        if (key == Key.Right && node.IsExpanded && node.Children.Count > 0) { return node.Children[0]; }
        return key == Key.Left && !node.IsExpanded ? node.Parent : null;
    }
}
