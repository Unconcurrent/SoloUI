using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Terminal;

internal sealed partial class TerminalWindow
{
    private static RectangleF ProjectPaneBounds(Control root, TerminalView target, RectangleF bounds)
    {
        if (root == target) return bounds;
        if (root is not SplitView split) return RectangleF.Empty;
        var padding = split.Padding;
        var room = padding.Inset(bounds.Size);
        var origin = new PointF(bounds.X + padding.Left, bounds.Y + padding.Top);
        var first = split.First;
        var second = split.Second;
        if (first is not { Visible: true })
            return second is { Visible: true } ? ProjectSlot(false, second, new(origin, room)) : RectangleF.Empty;
        if (second is not { Visible: true }) return ProjectSlot(true, first, new(origin, room));
        var slots = split.ReadPanePlacement(room, origin);
        return VisibleWithin(target, first)
            ? ProjectSlot(true, first, slots.First)
            : ProjectSlot(false, second, slots.Second);

        RectangleF ProjectSlot(bool leading, Control child, RectangleF slot)
        {
            return ProjectPaneBounds(child, target, split.DesignPane(leading).ContentPlacement(slot));
        }
    }

    internal bool MoveDockedTab(TerminalDockSplit split, TerminalView target, TerminalDockEdge edge) =>
        MovePaneBeside(split, target, edge);
}
