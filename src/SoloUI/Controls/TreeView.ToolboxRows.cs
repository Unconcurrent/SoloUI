using System.Drawing;
using SoloUI.Visuals;
using Font = SoloUI.Text.Font;

namespace SoloUI.Controls;

public partial class TreeView
{
    internal TreeToolboxRows? ReadToolboxRows(TreeNode? parent, int parentRow)
    {
        if (GetType() != typeof(TreeView) || Surface is null || !HasExplicitSize || IsLayoutDirty || IsMeasureDirty ||
            !HasStableToolboxRowArea(ItemCount + 1)) { return null; }

        var viewport = ToolboxRowClip();
        int index = FindToolboxAppendRow(parent, parentRow, viewport);
        if (index < 0) { return null; }
        var row = Rectangle.Intersect(ToolboxRowPixels(index), viewport);
        if (row.Width <= 0 || row.Height <= 0) { return null; }

        int bottom = Math.Min(ToolboxRowPixels(ItemCount).Bottom, viewport.Bottom);
        var damage = Rectangle.FromLTRB(viewport.Left, row.Top, viewport.Right, bottom);
        return new(index, ItemCount, parent is null ? 0 : parent.Depth + 1, _visible.OrderVersion, _visible.IdentityPaintVersion,
            viewport, row, damage, ToolboxRenderedScroll, EffectiveTheme, Font, BackColor, ForeColor);
    }

    private int FindToolboxAppendRow(TreeNode? parent, int parentRow, Rectangle viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0) { return -1; }
        if (parent is null) { return ItemCount; }
        if (!parent.IsExpanded || parent.Children.Count == 0 || (uint)parentRow >= (uint)ItemCount ||
            !ReferenceEquals(_visible[parentRow], parent)) { return -1; }

        int depth = parent.Depth;
        for (int row = parentRow + 1; ToolboxRowPixels(row).Top < viewport.Bottom; row++)
        {
            // The next row outside this preorder span is the append ordinal. Do not examine hidden rows below the clip.
            if (row == ItemCount || _visible[row].Depth <= depth) { return row; }
        }
        return -1;
    }

    private Rectangle ToolboxRowClip() => Rectangle.Intersect(ScrollCopyArea, WindowFrame.ClipOf(this));

    private Rectangle ToolboxRowPixels(int index)
    {
        var row = RowBounds(index);
        var clip = ScrollCopyArea;
        float scale = Surface?.Scale ?? 1;
        return Rectangle.FromLTRB(clip.Left, PhysicalBounds.Top + LayoutRounding.PhysicalEdge(row.Top, scale),
            clip.Right, PhysicalBounds.Top + LayoutRounding.PhysicalEdge(row.Bottom, scale));
    }

    internal bool MatchesToolboxInsertion(TreeToolboxRows proposal, TreeNode child) =>
        Surface is not null && !IsLayoutDirty && !IsMeasureDirty && ItemCount == proposal.Count + 1 &&
        _visible.OrderVersion == unchecked(proposal.Order + 1) && _visible.IdentityPaintVersion == proposal.Paint &&
        ReferenceEquals(_visible[proposal.Index], child) && child.Depth == proposal.Depth &&
        ReferenceEquals(EffectiveTheme, proposal.Theme) && Font == proposal.Font &&
        BackColor == proposal.BackColor && ForeColor == proposal.ForeColor &&
        ToolboxRenderedScroll == proposal.Scroll && ToolboxRowClip() == proposal.Viewport &&
        Rectangle.Intersect(ToolboxRowPixels(proposal.Index), proposal.Viewport) == proposal.Row;

    internal (TreeNode? Focus, bool Keyboard, ItemRange[] Ranges) ReadToolboxSelection(int index)
    {
        var runs = new List<ItemRange>(SelectedRanges.Count);
        foreach (var selected in SelectedRanges)
        {
            int before = Math.Clamp(index - selected.Start, 0, selected.Count);
            if (before > 0) { runs.Add(new(selected.Start, before)); }
            if (before < selected.Count) { runs.Add(new(selected.Start + before + 1, selected.Count - before)); }
        }
        return (FocusedNode, HasKeyboardFocus, runs.ToArray());
    }

    internal bool IsSelectedToolboxNode(TreeNode node) =>
        SelectedCount != 0 && _visible.IndexOf(node) is var index and >= 0 && IsSelected(index);

    private protected override ToolboxTreePaint? ReadToolboxRowPaint() =>
        Window?.ActiveDesignSurface?.ToolboxTreePaint is { } paint && ReferenceEquals(paint.Tree, this) &&
        paint.Rows.Order == _visible.OrderVersion && paint.Rows.Paint == _visible.IdentityPaintVersion ? paint : null;

    private protected override void PrepareToolboxRow(Rows rows, Theme theme, ToolboxTreePaint paint, int row,
        RectangleF bounds, Color foreground)
    {
        int live = paint.Rows.LiveIndex(row);
        if (live < 0)
        {
            PrepareTreeRow(rows, theme, null, paint.Caption, paint.Rows.Depth, bounds, foreground);
            return;
        }
        var node = _visible[live];
        PrepareTreeRow(rows, theme, node, CachedText(live), node.Depth, bounds, foreground);
    }
}

internal readonly record struct TreeToolboxRows(int Index, int Count, int Depth, int Order, int Paint,
    Rectangle Viewport, Rectangle Row, Rectangle Damage, double Scroll, Theme Theme, Font Font, Color BackColor, Color ForeColor)
{
    internal int LiveIndex(int row) => row == Index ? -1 : row > Index ? row - 1 : row;
    internal int ProjectedIndex(int row) => row >= Index ? row + 1 : row;
}

internal readonly record struct ToolboxTreePaint(TreeView Tree, TreeToolboxRows Rows, string Caption);
