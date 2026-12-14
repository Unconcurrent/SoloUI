using System.Drawing;
using SoloUI.Drawing;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private void ApplyScrollMoves(SurfaceRoot window, Size size, Bitmap? image, float scale, Rectangle priorRing)
    {
        var moves = window.ScrollMoves;
        foreach (var move in moves)
        {
            if (move.Terminal) { continue; }
            var viewport = move.Viewport;
            if (viewport.Surface != window || !viewport.IsVisibleInTree || viewport.PhysicalBounds.IsEmpty)
            {
                continue;
            }

            var area = viewport.ScrollCopyArea;
            if (area.IsEmpty) { continue; }
            bool copyable = CanCopyScroll(window, in move, area, size, scale, priorRing)
                && (image is not null || !OverlappingScroll(moves, in move));
            if (!copyable)
            {
                window.AddDamage(area);
                continue;
            }

            if (image is not null) { CopyWithin(image, area, move.Move); }
            else if (move.Move == Point.Empty) { continue; }
            AddExposed(window, area, move.Move);
            if (viewport is Controls.ScrollViewport)
            {
                var overlap = area;
                overlap.Offset(move.Move);
                AddStationaryPaint(window, viewport, Rectangle.Intersect(area, overlap));
            }
            _rasterScrolls.Add(new(area, move.Move));
        }

    }

    // Every descendant took the exact same pixel displacement. Repaint the
    // bounds of any painter that can depend on window coordinates or the clip.
    private static void AddStationaryPaint(SurfaceRoot window, Control parent, Rectangle overlap)
    {
        foreach (var child in parent.Children)
        {
            if (!child.Visible || !child.PhysicalBounds.IntersectsWith(overlap)) { continue; }
            var visible = Rectangle.Intersect(overlap, child.PhysicalBounds);
            if (!child.HasTranslatablePaint()) { window.AddDamage(visible); }
            else { AddStationaryPaint(window, child, visible); }
        }
    }

    private bool CanCopyScroll(SurfaceRoot window, in ScrollMove move, Rectangle area, Size size, float scale, Rectangle priorRing)
    {
        var viewport = move.Viewport;
        return CanTranslateViewport(window, in move, area, size, scale, priorRing)
            && viewport.CanCopyScrollArea(area) && !window.Damage.Intersects(area)
            && Math.Abs((long)move.Move.X) < area.Width && Math.Abs((long)move.Move.Y) < area.Height
            && (!move.Arranged || CanCopyArrangedScroll(window, in move));
    }

    private bool CanTranslateViewport(SurfaceRoot window, in ScrollMove move, Rectangle area, Size size, float scale,
        Rectangle priorRing) => window.Root is not Window { EffectiveBackdrop.OpacityPercent: < 100 }
            && move.Valid && move.Area == area && move.Scale == scale && ClipOf(move.Viewport).Contains(area)
            && !_designMoveSource.IntersectsWith(area) && !_designMoveDestination.IntersectsWith(area)
            && _designMove?.Geometry?.Covers(area) != true
            && !priorRing.IntersectsWith(area) && !IsCoveredAbove(move.Viewport, area)
            && new Rectangle(Point.Empty, size).Contains(area);

    private bool CanCopyArrangedScroll(SurfaceRoot window, in ScrollMove move)
    {
        var destination = move.Area;
        destination.Offset(move.Move);
        destination.Intersect(move.Area);
        if (_hoverPaintDamage?.Intersects(destination) == true) { return false; }
        foreach (var request in window.PaintRequests)
        {
            if (request.Surface == window && request.Visible && ClipOf(request).IntersectsWith(destination)) { return false; }
        }
        return !OverlappingScroll(window.ScrollMoves, in move);
    }

    private static bool OverlappingScroll(List<ScrollMove> moves, in ScrollMove move)
    {
        foreach (var other in moves)
        {
            if (other.Viewport != move.Viewport && other.Area.IntersectsWith(move.Area)) { return true; }
        }
        return false;
    }

    // Clip the destination to the moving viewport before using the overlap-safe bitmap copy.
    private static void CopyWithin(Bitmap image, Rectangle area, Point move)
    {
        var destination = Rectangle.Intersect(area, new Rectangle(area.X + move.X, area.Y + move.Y, area.Width, area.Height));
        if (destination.IsEmpty)
        {
            return;
        }

        var source = new Rectangle(destination.X - move.X, destination.Y - move.Y, destination.Width, destination.Height);
        BitmapScrolling.MovePixels(image, source, destination.Location);
    }

    // The strips the move uncovered, which hold no copied content and must be painted.
    private static void AddExposed(SurfaceRoot window, Rectangle area, Point move)
    {
        if (move.Y > 0)
        {
            window.AddDamage(new Rectangle(area.X, area.Y, area.Width, move.Y));
        }
        else if (move.Y < 0)
        {
            window.AddDamage(new Rectangle(area.X, area.Bottom + move.Y, area.Width, -move.Y));
        }

        if (move.X > 0)
        {
            window.AddDamage(new Rectangle(area.X, area.Y, move.X, area.Height));
        }
        else if (move.X < 0)
        {
            window.AddDamage(new Rectangle(area.Right + move.X, area.Y, -move.X, area.Height));
        }
    }

    // Whether a control painted after the viewport, a later sibling of it or of an ancestor, overlaps it.
    private static bool IsCoveredAbove(Control viewport, Rectangle area)
    {
        for (var current = viewport; current.Parent is { } parent; current = parent)
        {
            if (parent.CompositionIfAny is { } composition)
            {
                foreach (var part in composition.Parts)
                {
                    if (part.Layer == CompositionLayer.Overlay && part.Part is VisualPart visual
                        && viewport.Window?.ActiveDesignSurface?.IsClearOverlay(visual, area) != true) { return true; }
                }
            }
            var siblings = parent.Children;
            var after = false;
            foreach (var sibling in siblings)
            {
                if (after && sibling.Visible && sibling.PhysicalBounds.IntersectsWith(area))
                {
                    return true;
                }

                after |= sibling == current;
            }
        }

        return false;
    }

}
