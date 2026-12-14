using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private SelectionDrag? _selectionDrag;
    private sealed record SelectionDrag(DesignPointerGesture Lease, Control Anchor, PointF Start, Edges Edges,
        Control[] Group, SelectionBox[] Boxes, bool Marquee);
    private readonly record struct SelectionBox(RectangleF Bounds, PointF Location, int Attachment, Control? Parent);

    private bool RouteSelectionPointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_selectionDrag is { } drag)
        {
            if (!drag.Lease.Matches(pointer)) { EndSelectionDrag(); }
            else
            {
                UpdateSelectionDrag(drag, pointer.WindowPosition,
                    pointer.Button == PointerButton.Left && (pointer.Buttons & PointerButtons.Left) == 0);
                return true;
            }
        }
        if (_placing is not null || pointer.Button != PointerButton.Left || pointer.Buttons != PointerButtons.Left ||
            (pointer.Modifiers & (KeyModifiers.Shift | KeyModifiers.Control | Shortcut.PrimaryModifier)) == 0 ||
            surface.HitTest(pointer.WindowPosition) is not { } hit) { return false; }
        ToggleMember(SelectableControl(hit));
        return true;
    }

    private bool BeginSelectionDrag(DesignPointerGesture lease, Control control, PointF point, Edges edges = Edges.None)
    {
        bool marquee = !_group.Contains(control);
        if (marquee && control != _original &&
            (control is not (Panel or StackPanel or Grid) || control == Selection || !DesignChildren(control).Any()))
        {
            return false;
        }
        if (!TryFinishInspectorDrafts()) { return true; }
        var boxes = _group.Select(item =>
            new SelectionBox(SelectionOverlay.WindowBounds(item), item.Location, item.Attachment, item.Parent)).ToArray();
        _selectionDrag = new(lease, control, point, edges, _group, boxes, marquee);
        return true;
    }

    private void EndSelectionDrag()
    {
        _selectionDrag = null;
        _overlay.GroupPreview = null;
        _overlay.Marquee = null;
        _surface?.InvalidateOverlay();
    }

    private void UpdateSelectionDrag(SelectionDrag drag, PointF point, bool complete)
    {
        if (drag.Group != _group || !drag.Lease.IsActive) { EndSelectionDrag(); return; }
        var start = drag.Start;
        float dx = point.X - start.X;
        float dy = point.Y - start.Y;
        float threshold = drag.Anchor.Surface?.DragThreshold ?? 4;
        if (drag.Edges == Edges.None && dx * dx + dy * dy <= threshold * threshold)
        {
            if (complete)
            {
                EndSelectionDrag();
                SelectControls(drag.Anchor == _original ? [] : [drag.Anchor]);
            }
            else
            {
                _overlay.GroupPreview = null;
                _overlay.Marquee = null;
                _surface?.InvalidateOverlay();
            }
            return;
        }
        if (drag.Marquee)
        {
            var rectangle = RectangleF.FromLTRB(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y),
                Math.Max(start.X, point.X), Math.Max(start.Y, point.Y));
            if (!complete) { _overlay.Marquee = rectangle; _surface?.InvalidateOverlay(); return; }
            EndSelectionDrag();
            SelectControls(DesignChildren(drag.Anchor).Where(child => SelectionOverlay.IsOnPreview(_original, child) &&
                rectangle.IntersectsWith(SelectionOverlay.WindowBounds(child))).ToArray());
            return;
        }
        var preview = _overlay.GroupPreview ?? new RectangleF[_group.Length];
        for (int i = 0; i < _group.Length; i++)
        {
            var item = _group[i];
            var basis = drag.Boxes[i];
            if (!SelectableMember(item) || item.Attachment != basis.Attachment || item.Parent != basis.Parent ||
                item.Location != basis.Location || SelectionOverlay.WindowBounds(item) != basis.Bounds)
            {
                EndSelectionDrag();
                return;
            }
            preview[i] = SelectionPreview(drag, point, basis, item);
        }
        if (!complete) { _overlay.GroupPreview = preview; _surface?.InvalidateOverlay(); return; }
        EndSelectionDrag();
        CommitSelectionDrag(drag, point, preview);
    }

    private RectangleF SelectionPreview(SelectionDrag drag, PointF point, SelectionBox basis, Control item)
    {
        var box = DraggedBounds(basis.Bounds, drag.Start, point, drag.Edges);
        if (drag.Edges != Edges.None)
        {
            var limits = ResolveResize(item);
            if ((drag.Edges & (Edges.Left | Edges.Right)) != 0) { box.Width = limits.Width.ClampExtent(box.Width); }
            if ((drag.Edges & (Edges.Top | Edges.Bottom)) != 0) { box.Height = limits.Height.ClampExtent(box.Height); }
            if ((drag.Edges & Edges.Left) != 0) { box.X = basis.Bounds.Right - box.Width; }
            if ((drag.Edges & Edges.Top) != 0) { box.Y = basis.Bounds.Bottom - box.Height; }
        }
        return box;
    }

    private void CommitSelectionDrag(SelectionDrag drag, PointF point, RectangleF[] preview)
    {
        var group = drag.Group;
        var hit = _surface?.HitTest(point);
        var target = drag.Edges == Edges.None && hit is not null && !group.Any(item => ContainsControl(item, hit))
            ? ReadToolboxPlacementSite(hit, group[0].GetType()) : null;
        bool transfer = target is { Owner: Window or Panel or Grid or StackPanel, Member: IDesignItems } site &&
            group.Any(item => item.Parent != site.Owner);
        if (transfer && (target is not { } destination || group.Any(item =>
            ReadToolboxPlacementSite(destination.Owner, item.GetType()) != destination ||
            FindOwner(item) is not { Member: IDesignItems, ChildOwner.Controls: not null }))) { return; }
        if (!transfer && !group.All(item => CanPosition(item) && (ResizeEdges(item) & drag.Edges) == drag.Edges)) { return; }
        ApplyTogether(() =>
        {
            for (int i = 0; i < group.Length; i++)
            {
                var item = group[i];
                var box = preview[i];
                var basis = drag.Boxes[i];
                if (transfer && target is { } parent && item.Parent != parent.Owner)
                {
                    MoveToContainer(item, FindOwner(item) ?? throw new OwnedChildStructureChangedException(), parent, box.X, box.Y);
                    continue;
                }
                if (CanPosition(item) && box.Location != basis.Bounds.Location)
                {
                    var offset = new SizeF(box.X - basis.Bounds.X, box.Y - basis.Bounds.Y);
                    SetGeometry(item, nameof(Control.Location), basis.Location + offset);
                }
                if (box.Size != basis.Bounds.Size && drag.Edges != Edges.None)
                {
                    SetGeometry(item, nameof(Control.Size), new SizeF(
                        box.Width == basis.Bounds.Width ? item.Size.Width : box.Width,
                        box.Height == basis.Bounds.Height ? item.Size.Height : box.Height));
                }
            }
            if (transfer) { RefreshTree(); }
            SelectControls(group);
        });
    }

    private static RectangleF DraggedBounds(RectangleF bounds, PointF start, PointF point, Edges edges)
    {
        float x = point.X - start.X;
        float y = point.Y - start.Y;
        if (edges == Edges.None)
        {
            bounds.Offset(x, y);
            return bounds;
        }
        float left = (edges & Edges.Left) != 0 ? Math.Min(bounds.Right, bounds.Left + x) : bounds.Left;
        float top = (edges & Edges.Top) != 0 ? Math.Min(bounds.Bottom, bounds.Top + y) : bounds.Top;
        float right = (edges & Edges.Right) != 0 ? Math.Max(bounds.Left, bounds.Right + x) : bounds.Right;
        float bottom = (edges & Edges.Bottom) != 0 ? Math.Max(bounds.Top, bounds.Bottom + y) : bounds.Bottom;
        return RectangleF.FromLTRB(left, top, right, bottom);
    }
}
