using System.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private DamageRegion? _hoverPaintScope;
    private DamageRegion? _hoverPaintDamage;

    private void PrepareHoverPaint(SurfaceRoot window)
    {
        if (window.HoverPaintRequests.Count == 0) { return; }
        var scope = _hoverPaintScope ??= new(64);
        var damage = _hoverPaintDamage ??= new(64);
        foreach (var control in window.HoverPaintRequests)
        {
            if (control.Surface != window || !control.Visible) { continue; }
            Rectangle clip = DesignMoveClip(control);
            if (control.HasInvariantHoverPaint) { scope.Add(clip); }
            else { damage.Add(clip); }
        }
        window.HoverPaintRequests.Clear();
        if (!scope.IsEmpty) { AddUncertainHoverPaint(window.Root, window.Root.PhysicalBounds, scope, damage); }
        scope.Clear();
    }

    // Use the same ancestral clip as painting. An uncertain painter covers its entire clipped subtree,
    // so only a painter that ignores other controls' hover state needs to be descended into.
    private static void AddUncertainHoverPaint(Control painter, Rectangle parentClip, DamageRegion scope, DamageRegion damage)
    {
        if (!painter.Visible) { return; }
        var clip = Rectangle.Intersect(parentClip, painter.PhysicalBounds);
        if (clip.Width <= 0 || clip.Height <= 0 || !scope.Intersects(clip)) { return; }
        if (!painter.IgnoresOtherHoverState)
        {
            foreach (var rectangle in scope.Rectangles.Span) { damage.Add(Rectangle.Intersect(clip, rectangle)); }
            return;
        }
        foreach (Control child in painter.Children) { AddUncertainHoverPaint(child, clip, scope, damage); }
    }

    private void CollectHoverPaint(SurfaceRoot window)
    {
        if (_hoverPaintDamage is not { } damage) { return; }
        foreach (var rectangle in damage.Rectangles.Span) { window.AddDamage(rectangle); }
        damage.Clear();
    }
}
