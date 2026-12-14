using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private static (TerminalDockSplit Split, string? Location)[] ReadDockLocations(Control root)
    {
        var groups = VisibleDockGroups(root).ToArray();
        var locations = new (TerminalDockSplit Split, string? Location)[groups.Length];
        for (int i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            string? location = null;
            if (groups.Length > 1 && group.Docked is { } moving)
            {
                // A zoomed pane can stand in for several groups. Retain their full-layout positions in that case.
                location = PositionInSplit(root, moving, visibleOnly: true) ?? PositionInSplit(root, moving, visibleOnly: false);
            }
            locations[i] = (group, location);
        }
        return locations;
    }

    private static string? PositionInSplit(Control root, Control moving, bool visibleOnly)
    {
        if (root == moving || root is not SplitView split) return null;
        Orientation axis = split.Orientation;
        int count = 0, first = 0, end = 0;
        Control? nested = null;
        CountSections(root);
        string? span = SectionLabel(axis == Orientation.Horizontal, first, end, count);
        string? inner = nested is null ? null : PositionInSplit(nested, moving, visibleOnly);
        return span is null ? inner : inner is null ? span : $"{span} / {inner}";

        void CountSections(Control? section)
        {
            if (section is null || visibleOnly && !section.Visible) return;
            int start = count;
            if (section is SplitView branch && branch.Orientation == axis)
            {
                CountSections(branch.First);
                CountSections(branch.Second);
            }
            else
            {
                count++;
                if (section != moving && VisibleWithin(moving, section)) nested = section;
            }

            if (section == moving || section == nested) (first, end) = (start, count);
        }
    }

    private static string? SectionLabel(bool horizontal, int first, int end, int count)
    {
        if (end <= first || first == 0 && end == count) return null;
        if (end - first > 1) return $"{(horizontal ? "Cols" : "Rows")} {first + 1}–{end}";
        if (first == 0) return horizontal ? "Left" : "Top";
        if (end == count) return horizontal ? "Right" : "Bottom";
        if (count == 3) return "Middle";
        return $"{(horizontal ? "Col" : "Row")} {first + 1}";
    }
}
