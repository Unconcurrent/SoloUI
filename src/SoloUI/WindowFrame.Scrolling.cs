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
            if (Refusal(window, in move, area, size, scale, priorRing, image is null) is { } reason)
            {
                viewport.ScrollCopyResult = reason;
                window.AddDamage(area);
                continue;
            }

            if (!move.Arranged) { viewport.ScrollCopyResult = "Copied"; }
            if (move.Arranged || window.Damage.Intersects(area))
            {
                // Damage already accumulated can refer to either side of the layout.
                // Preserve it and repair its translated footprint as well.
                var extra = _scrollDamage ??= new(64);
                extra.Clear();
                foreach (var region in window.Damage.Rectangles.Span)
                {
                    var moved = Rectangle.Intersect(region, area);
                    moved.Offset(move.Move);
                    extra.Add(Rectangle.Intersect(area, moved));
                }
                window.Damage.Add(extra);
                if (priorRing.IntersectsWith(area))
                {
                    var ghost = Rectangle.Intersect(priorRing, area);
                    ghost.Offset(move.Move);
                    window.AddDamage(Rectangle.Intersect(area, ghost));
                    window.AddDamage(priorRing);
                }
            }
            if (image is not null) { CopyWithin(image, area, move.Move); }
            else if (move.Move == Point.Empty) { continue; }
            AddExposed(window, area, move.Move);
            var overlap = area;
            overlap.Offset(move.Move);
            viewport.RepairScroll(window, Rectangle.Intersect(area, overlap));
            _rasterScrolls.Add(new(area, move.Move));
        }
        if (moves.Count > 0) { window.Owner.ActiveDesignSurface?.ScrollDecisionChanged?.Invoke(); }
    }

    private DamageRegion? _scrollDamage;

    private bool CanTranslateViewport(SurfaceRoot window, in ScrollMove move, Rectangle area, Size size, float scale,
        Rectangle priorRing) => window.Root is not Window { EffectiveBackdrop.OpacityPercent: < 100 }
            && _host.Desktop?.Overlaps(area, scale) != true
            && move.Valid && move.Area == area && move.Scale == scale && ClipOf(move.Viewport).Contains(area)
            && !_designMoveSource.IntersectsWith(area) && !_designMoveDestination.IntersectsWith(area)
            && _designMove?.Geometry?.Covers(area) != true
            && (move.Arranged || !priorRing.IntersectsWith(area)) && !IsCoveredAbove(move.Viewport, area)
            && new Rectangle(Point.Empty, size).Contains(area);

    private string? Refusal(SurfaceRoot window, in ScrollMove move, Rectangle area, Size size, float scale,
        Rectangle priorRing, bool deferred)
    {
        if (!move.Valid || move.Scale != scale || move.Area != area) { return "Repaint: geometry changed"; }
        if (!CanTranslateViewport(window, in move, area, size, scale, priorRing)) { return "Repaint: clipping or overlay"; }
        if (Math.Abs((long)move.Move.X) >= area.Width || Math.Abs((long)move.Move.Y) >= area.Height) { return "Repaint: no overlap"; }
        if (!move.Viewport.CanCopyScrollArea(area)) { return "Repaint: background or overlay"; }
        if ((deferred || move.Arranged) && OverlappingScroll(window.ScrollMoves, in move)) { return "Repaint: overlapping moves"; }
        return null;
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
