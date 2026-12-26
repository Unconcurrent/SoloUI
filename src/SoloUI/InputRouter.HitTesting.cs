using System.Drawing;

namespace SoloUI;

internal sealed partial class InputRouter
{
    // The physical pixel containing the point: pixel [x, x + 1) holds every coordinate whose scaled value floors to x.
    private Point PhysicalPoint(PointF position)
    {
        var scale = _surface.Scale;
        return new Point(LayoutRounding.ContainingPixel(position.X, scale), LayoutRounding.ContainingPixel(position.Y, scale));
    }

    internal bool IsDesignMoveHit(in DesignMovePaint move) => ReferenceEquals(ReadDesignMoveHit(move), move.Target);

    internal Control? ReadDesignMoveHit(in DesignMovePaint move) =>
        _pointerInside ? HitTest(_surface.Root, PhysicalPoint(_lastPointer), move) : null;

    private static Control? HitTest(Control control, Point physical, DesignMovePaint? projection = null, bool touch = false)
    {
        if ((!control.Visible && projection?.Geometry?.ShowsScrollPart(control) != true) ||
            !HitBounds(control, projection).Contains(physical) || control.IsPointerTransparent)
        {
            return null;
        }

        var children = control.Children;
        for (var index = children.Length - 1; index >= 0; index--)
        {
            // Children are clipped to their parent, so a hit outside the parent never reaches them.
            if (HitTest(children[index], physical, projection, touch) is { } hit)
            {
                return hit;
            }
        }

        // A layout-only wrapper such as a grid cell is never the target itself; the hit goes to its parent.
        return control.IsHitTarget || touch && control.DirectTouchGestures != Input.TouchGestures.None ? control : null;
    }

    private static Rectangle HitBounds(Control control, DesignMovePaint? projection)
    {
        if (projection is not { } view) { return control.PhysicalBounds; }
        if (view.Geometry is { } geometry) { return geometry.Bounds(control); }
        var bounds = control.PhysicalBounds;
        bounds.Offset(view.Shift(control));
        return bounds;
    }
}
