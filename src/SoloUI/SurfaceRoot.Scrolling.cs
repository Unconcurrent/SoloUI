using System.Drawing;

namespace SoloUI;

/// <content>Scroll by copy (section 14): the scroll moves recorded for the next frame and the translation in progress.</content>
internal sealed partial class SurfaceRoot
{
    internal long ScrollRevision { get; private set; }
    internal void ScrollChanged() => ScrollRevision++;

    private readonly List<ScrollMove> _scrollMoves = new(4);
    private bool _translationMovesGeometry;
    private Control? _arrangingScroll;
    private Rectangle _arrangingScrollArea;

    // A rich layout may defer its own row placement damage until it proves one completed translation.
    // A failed trial repaints the entire deferred region. Ordinary paint requests are never deferred here.
    internal bool BeginArrangedScroll(Control viewport, Rectangle area)
    {
        if (_arrangingScroll is not null || TranslatingViewport is not null || area.IsEmpty) { return false; }
        _arrangingScroll = viewport;
        _arrangingScrollArea = area;
        return true;
    }

    internal void EndArrangedScroll(Control viewport, Point move, bool proven)
    {
        var area = _arrangingScrollArea;
        _arrangingScroll = null;
        _arrangingScrollArea = Rectangle.Empty;
        if (!proven || !RecordScroll(viewport, move, Scale, arranged: true)) { AddDamage(area); }
    }

    internal bool IsArrangedScrollChild(Control parent, Control child) =>
        _arrangingScroll == parent && child.RowOperationPin is not null;

    internal void AddPlacementDamage(Control control, Rectangle bounds)
    {
        if (_arrangingScroll is { } viewport)
        {
            for (var current = control; current.Parent is { } parent; current = parent)
            {
                if (parent != viewport) { continue; }
                if (IsArrangedScrollChild(parent, current))
                {
                    var clipped = Rectangle.Intersect(bounds, viewport.PhysicalBounds);
                    if (clipped.Width <= 0 || clipped.Height <= 0 || _arrangingScrollArea.Contains(clipped)) { return; }
                }
                break;
            }
        }
        // Painting never escapes the ancestors. A moving ancestor already damages its former footprint.
        if (control.Parent is { } container) bounds.Intersect(WindowFrame.ClipOf(container));
        AddDamage(bounds);
    }

    /// <summary>
    /// Gets a count that changes whenever a control on the surface gets new physical bounds, other than content translating
    /// with a scrolled viewport, or a control joins or leaves the tree; facts derived from arranged bounds stay valid while
    /// it is unchanged, even in the middle of a layout pass.
    /// </summary>
    internal int GeometryVersion { get; private set; }

    /// <summary>Records that arranged geometry or the tree changed.</summary>
    internal void GeometryChanged()
    {
        GeometryVersion++;
        if (_webViews is { Count: > 0 }) { RequestFrame(); }
    }

    /// <summary>Gets the scroll moves recorded since the last frame, one per viewport.</summary>
    internal List<ScrollMove> ScrollMoves => _scrollMoves;

    /// <summary>Gets the viewport whose content is being placed under a pure translation, or null.</summary>
    internal Control? TranslatingViewport { get; private set; }

    /// <summary>Gets the translation, in physical pixels, of the content placed while <see cref="TranslatingViewport"/> is set.</summary>
    internal Point Translation { get; private set; }

    /// <summary>
    /// Records that <paramref name="viewport"/>'s content moves by <paramref name="move"/> whole physical pixels, so the
    /// next frame can copy its pixels instead of repainting it; several moves of one viewport combine.
    /// </summary>
    /// <returns><see langword="false"/> when no live surface would consume the move, as after the surface closed.</returns>
    internal bool RecordScroll(Control viewport, Point move, float scale, bool arranged = false, bool terminal = false)
    {
        // Moves belong to the live surface's image; without one there is nothing to copy and nothing to keep.
        if (Host is not { Native: not null })
        {
            return false;
        }

        var area = viewport.ScrollCopyArea;
        for (var index = 0; index < _scrollMoves.Count; index++)
        {
            var existing = _scrollMoves[index];
            if (existing.Viewport == viewport)
            {
                // Edge case: moves recorded at different scales cannot be combined; the frame then repaints the viewport.
                var combined = new Point(existing.Move.X + move.X, existing.Move.Y + move.Y);
                _scrollMoves[index] = existing with
                {
                    Move = combined,
                    Valid = !arranged && !existing.Arranged && existing.Terminal == terminal && existing.Valid &&
                        existing.Scale == scale && existing.Area == area,
                };
                RequestFrame();
                return true;
            }
        }

        _scrollMoves.Add(new ScrollMove(viewport, area, move, scale, Valid: true, arranged, terminal));
        RequestFrame();
        return true;
    }

    /// <summary>Drops the moves of viewports inside a subtree leaving the surface, so nothing keeps them.</summary>
    private void ForgetScrollMoves(Control root)
    {
        for (var index = _scrollMoves.Count - 1; index >= 0; index--)
        {
            for (Control? current = _scrollMoves[index].Viewport; current is not null; current = current.Parent)
            {
                if (current == root)
                {
                    _scrollMoves.RemoveAt(index);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Starts placing <paramref name="viewport"/>'s content under its recorded move, so controls that only translate with
    /// it add no damage; returns false when no valid move is recorded or another translation is already in progress.
    /// </summary>
    internal bool BeginTranslation(Control viewport)
    {
        if (TranslatingViewport is not null || _arrangingScroll is not null)
        {
            Invalidate(viewport);
            return false;
        }

        foreach (var move in _scrollMoves)
        {
            if (move.Viewport == viewport && move.Valid)
            {
                TranslatingViewport = viewport;
                Translation = move.Move;
                TranslationStamp++;

                // Content moving together keeps its relations to itself, and a backdrop walk from inside stops at an
                // opaque scroll view. Through a transparent one, nested views move against what lies behind it, so the
                // facts derived from arranged geometry are decided again: the change spans the whole translation, so
                // nothing read while bounds are still moving survives its end.
                _translationMovesGeometry = !viewport.HasOpaqueScrollBackdrop();
                if (_translationMovesGeometry)
                {
                    GeometryChanged();
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>Gets a count of translations started, so each control can record that it moved in the current one.</summary>
    internal int TranslationStamp { get; private set; }

    /// <summary>
    /// Ends the translation <see cref="BeginTranslation"/> started. Each visible control must take the exact recorded
    /// move. The frame checks which of the translated controls also have reusable pixels.
    /// </summary>
    internal void EndTranslation()
    {
        if (TranslatingViewport is { } viewport && Translation != Point.Empty)
        {
            var area = viewport.ScrollCopyArea;
            var moved = area;
            moved.Offset(Translation);
            if (!GeometryWasTranslated(viewport, Rectangle.Intersect(area, moved))) { Invalidate(viewport); }
        }

        if (_translationMovesGeometry)
        {
            GeometryChanged();
            _translationMovesGeometry = false;
        }

        TranslatingViewport = null;
        Translation = Point.Empty;
    }

    // Once a parent is known to have moved exactly, its children cannot have
    // supplied any copied pixels outside its translated clip. Their layout may
    // have been deferred entirely while the parent was outside the viewport.
    private bool GeometryWasTranslated(Control parent, Rectangle overlap)
    {
        foreach (var child in parent.Children)
        {
            if (!child.Visible || child.PhysicalBounds.IsEmpty)
            {
                continue;
            }

            if (child.TranslatedIn != TranslationStamp) { return false; }
            var visible = Rectangle.Intersect(overlap, child.PhysicalBounds);
            if (visible.Width > 0 && visible.Height > 0 && !GeometryWasTranslated(child, visible)) { return false; }
        }

        return true;
    }

    // A nested translation cannot be told apart from its outer one, so its viewport is repainted instead.
    private void Invalidate(Control viewport)
    {
        for (var index = 0; index < _scrollMoves.Count; index++)
        {
            if (_scrollMoves[index].Viewport == viewport)
            {
                _scrollMoves[index] = _scrollMoves[index] with { Valid = false };
            }
        }
    }
}

/// <summary>A viewport's content moved by whole physical pixels since the last frame, at the scale it was recorded.</summary>
internal readonly record struct ScrollMove(Control Viewport, Rectangle Area, Point Move, float Scale,
    bool Valid, bool Arranged, bool Terminal);
