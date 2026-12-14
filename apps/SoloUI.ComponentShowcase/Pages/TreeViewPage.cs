using SoloUI.Controls;

namespace SoloUI.ComponentShowcase.Pages;

/// <summary>The TreeView page: folders whose children are created when first expanded.</summary>
internal static class TreeViewPage
{
    public static Control Create()
    {
        var tree = new TreeView { Name = "DocumentFolders", Dock = Edges.Fill };
        var route = new BreadcrumbBar { Name = "DocumentRoute", Dock = Edges.Top, Margin = new(0, 0, 0, 8) };
        foreach (var name in new[] { "Documents", "Music", "Pictures", "Projects" })
        {
            tree.Nodes.Add(new TreeNode(name) { HasChildren = true, Detail = "folder" });
        }

        tree.Expanding += static (_, e) =>
        {
            for (var child = 1; child <= 5; child++)
            {
                var folder = child % 2 == 0;
                string caption = folder && child == 2 && e.Node.Parent is not null ? e.Node.Text : e.Node.Text + " " + child;
                e.AddChild(new TreeNode(caption) { HasChildren = folder, Detail = folder ? "folder" : null });
            }
            return default;
        };

        tree.SelectionChanged += (_, _) =>
        {
            var segments = new List<BreadcrumbSegment>();
            if (tree.SelectedRanges.Count > 0)
            {
                for (TreeNode? node = tree.NodeAt(tree.SelectedRanges[0].Start); node is not null; node = node.Parent)
                {
                    segments.Add(new(node, node.Text));
                }
            }
            segments.Reverse();
            route.Segments = segments;
            return default;
        };
        route.SegmentInvoked += (_, e) =>
        {
            if (e.Segment.Key is not TreeNode node) { return default; }
            int index = tree.IndexOf(node);
            if (index >= 0)
            {
                tree.Select(index);
                tree.ScrollIntoView(index);
                _ = tree.Focus();
            }
            return default;
        };

        return new Panel { Padding = new(16), Controls = [route, tree] };
    }
}
