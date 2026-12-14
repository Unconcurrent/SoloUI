using System.Drawing;

namespace SoloUI;

public sealed partial class DesignSurface
{
    internal DesignMovePaint? MovePaint { get; private set; }
    internal DesignMovePaint? ToolboxReflowPaint { get; private set; }
    internal Action? PrepareMovePaint { get; set; }
    internal Action? LayoutProjectionChanged { get; set; }
    internal Action? RevealKeyboardChanged { get; set; }
    internal Func<Rectangle, bool>? OverlayCovers { get; set; }

    internal void PresentMove(DesignMovePaint? move)
    {
        if (MovePaint == move) { return; }
        MovePaint = move;
        _window.OwnSurface.RequestFrame();
    }

    internal void PresentToolboxReflow(DesignMovePaint? reflow)
    {
        if (ToolboxReflowPaint == reflow) { return; }
        ToolboxReflowPaint = reflow;
        _window.OwnSurface.RequestFrame();
    }

    internal bool IsClearOverlay(VisualPart visual, Rectangle area) =>
        ReferenceEquals(visual, _overlay) && OverlayCovers?.Invoke(area) == false;

    internal bool IsSelectionOverlay(VisualPart visual) =>
        OverlayCovers is not null && ReferenceEquals(visual, _overlay);

    internal void DamageOverlay(Rectangle area)
    {
        _window.OwnSurface.AddDamage(area);
        _window.OwnSurface.RequestFrame();
    }
}

internal readonly record struct DesignMovePaint(Control Target, Point Offset, DesignMoveGeometry? Geometry = null,
    bool RebaseChildHover = false)
{
    internal Point Shift(Control control)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, Target)) { return Offset; }
        }
        return Point.Empty;
    }
}
