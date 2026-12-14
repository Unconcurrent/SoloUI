using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private LayoutGesture? _layout;

    private void OnOriginalTouch(SurfaceRoot source, DesignPointerGesture lease, TouchGesture gesture)
    {
        if (!IsActive || _surface is not { } surface) { return; }
        if (source.Root is Popup popup)
        {
            OnDesignPopupTouch(popup, source.Router, in gesture);
            return;
        }
        if (_selectionDrag is { } drag && drag.Lease == lease)
        {
            if (gesture.Phase == TouchGesturePhase.Cancelled) { EndSelectionDrag(); }
            else { UpdateSelectionDrag(drag, gesture.Position, gesture.Phase == TouchGesturePhase.Completed); }
            return;
        }
        if (gesture.Phase == TouchGesturePhase.Cancelled)
        {
            if (_layout?.Gesture == lease) { ClearLayoutPreview(); }
            return;
        }
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            BeginOriginalTouch(surface, lease, gesture.Position);
            return;
        }
        if (_layout is { } active && active.Gesture == lease)
        {
            if (gesture.Phase == TouchGesturePhase.Updated) { UpdateLayoutPreview(active, gesture.Position); }
            else if (gesture.Phase == TouchGesturePhase.Completed) { CompleteLayout(active, gesture.Position); }
        }
        else if (_placing is not null && gesture.Phase == TouchGesturePhase.Completed &&
            !CrossedTouchPlacementThreshold(gesture) && surface.HitTest(gesture.Position) is { } placement)
        {
            PlaceAt(ResolveTitleBarHit(placement) ?? SelectableControl(placement), gesture.Position);
        }
        else if (gesture.Phase == TouchGesturePhase.Completed && !CrossedTouchPlacementThreshold(gesture))
        {
            RevealFromTouch(source.Router, in gesture);
        }
    }

    private void BeginOriginalTouch(DesignSurface surface, DesignPointerGesture lease, PointF point)
    {
        if (_placing is not null || _layout is { Gesture.IsActive: true }) { return; }
        if (Selection is { } selected && ReadLayoutHandle(point) is var edges && edges != Edges.None)
        {
            BeginLayout(lease, selected, point, edges);
            return;
        }
        if (HitsLayoutHandle(point)) { return; }
        if (surface.HitTest(point) is not { } hit || hit is MenuItem { Parent: MenuBar, Submenu: not null } ||
            hit.Parent is DatePicker date && date.IsCalendarButton(hit)) { return; }
        var control = SelectableControl(hit);
        if (BeginSelectionDrag(lease, control, point)) { return; }
        if (!ReferenceEquals(Selection, control) && !SelectFromUser(control)) { return; }
        if (ReferenceEquals(Selection, control)) { BeginLayout(lease, control, point, Edges.None); }
    }

    private static bool CrossedTouchPlacementThreshold(in TouchGesture gesture)
    {
        var delta = gesture.Position - new SizeF(gesture.Start.X, gesture.Start.Y);
        return delta.X * delta.X + delta.Y * delta.Y > 64;
    }

    private void HandlePointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_layout is { } active)
        {
            if (!active.Gesture.Matches(pointer) || !CanContinueLayout(active))
            {
                ClearLayoutPreview();
            }
            else if (pointer.Button == PointerButton.Left && (pointer.Buttons & PointerButtons.Left) == 0)
            {
                CompleteLayout(active, pointer.WindowPosition);
                return;
            }
            else if (pointer.Button == PointerButton.None)
            {
                UpdateLayoutPreview(active, pointer.WindowPosition);
                return;
            }
        }

        var hit = surface.HitTest(pointer.WindowPosition);
        var control = hit is null ? null : SelectableControl(hit);
        if (pointer.Button == PointerButton.None && !ReferenceEquals(control, _overlay.Hover))
        {
            _overlay.Hover = control;
            surface.InvalidateOverlay();
        }
        if (pointer.Button != PointerButton.Left || (pointer.Buttons & PointerButtons.Left) == 0 ||
            surface.TrackPointerGesture(pointer) is not { } gesture || control is null)
        {
            return;
        }

        var placementHit = ResolveTitleBarHit(hit) ?? control;
        if (PlaceAt(placementHit, pointer.WindowPosition)) { return; }
        if (BeginSelectionDrag(gesture, control, pointer.WindowPosition)) { return; }
        bool alreadySelected = ReferenceEquals(Selection, control);
        if (!alreadySelected && !SelectFromUser(control)) { return; }
        if (!ReferenceEquals(Selection, control)) { return; }
        if (pointer.ClickCount == 2)
        {
            ClearLayoutPreview();
            AddDefaultBinding(control);
            return;
        }
        BeginLayout(gesture, control, pointer.WindowPosition, Edges.None);
    }

    private void BeginLayout(DesignPointerGesture gesture, Control control, PointF position, Edges edges)
    {
        if (_group.Length > 0 && edges != Edges.None)
        {
            _ = BeginSelectionDrag(gesture, control, position, edges);
            return;
        }
        if (gesture.IsActive && CanPreviewLayout(control, edges) && control.Parent is { } parent)
        {
            var bounds = SelectionOverlay.WindowBounds(control);
            var authority = edges == Edges.None ? _catalog.FindMoveProjection(_original, control) : default;
            var operation = edges == Edges.None ? DesignLayoutOperation.Move : DesignLayoutOperation.Resize;
            var projection = _catalog.FindLayoutProjection(_original, control, operation);
            _layout = new(gesture, control, parent, position, bounds, control.Location,
                edges, control.Attachment, control.PhysicalBounds, control.Surface!.Scale)
            {
                HasPublicClaim = projection.Claimed,
                PublicRegistration = !authority.Claimed && projection.Registration is { } registration &&
                    registration.Bind(_showing) ? registration : null,
                HasPrivateClaim = authority.Claimed,
                PrivateClaim = authority.Claim,
                ResizeBasis = edges == Edges.None ? null : ReadResizePair(control),
                ResizeRevision = control.DesignResizeRequestRevision,
                CellResizeBasis = edges != Edges.None && control is TableView table ? table.ReadCellResizeBasis() : null,
            };
        }
    }

    private Control SelectableControl(Control hit)
    {
        for (var control = hit; control.Parent is { } parent; control = parent)
        {
            if (_document.IsIncluded(control) || LiveChildren(parent, parent.Design).Any(child => ReferenceEquals(child, control)))
            {
                return control;
            }
        }
        return _original;
    }

    private bool CanDock(Control control) =>
        IsActive && control.Parent is Window or Panel && IsLiveAuthoringOwner(control);

    private bool CanPosition(Control control) => CanDock(control) && control.Dock == Edges.None;

    private bool CanPreviewPosition(Control control) =>
        SelectionOverlay.IsOnPreview(_original, control) && (CanPosition(control) ||
            control.Parent is Grid or StackPanel && IsLiveAuthoringOwner(control));

    private Edges ResizeEdges(Control control) => ResolveResize(control).Edges;

    private bool CanPreviewLayout(Control control, Edges edges) => edges == Edges.None ? CanPreviewPosition(control)
        : SelectionOverlay.IsOnPreview(_original, control) && (ResizeEdges(control) & edges) == edges;

    private bool CanContinueLayout(LayoutGesture gesture) =>
        ReferenceEquals(Selection, gesture.Control) && gesture.Control.Parent == gesture.Parent
        && gesture.Control.Attachment == gesture.Attachment && CanPreviewLayout(gesture.Control, gesture.Edges)
        && MoveBasisIsCurrent(gesture)
        && (gesture.ResizeBasis is null || ResizeGestureIsCurrent(gesture));

    private static bool ResizeGestureIsCurrent(LayoutGesture gesture) =>
        gesture.Control.DesignResizeRequestRevision == gesture.ResizeRevision &&
        (gesture.Control is not TableView table || table.ReadCellResizeBasis() == gesture.CellResizeBasis);

    private static bool MoveBasisIsCurrent(LayoutGesture gesture) =>
        gesture.Control.Location == gesture.Location && gesture.Control.PhysicalBounds == gesture.Physical
        && gesture.Control.Surface?.Scale == gesture.Scale;

    private void RetireIneligibleLayout()
    {
        if (_layout is not { } active) { return; }
        if (!active.Gesture.IsActive) { ClearLayoutPreview(); }
        else if (!CanContinueLayout(active))
        {
            if (active.HasPublicClaim && active.Latest.HasValue) { RefusePublicProjection(); }
            else { ClearLayoutPreview(); }
        }
    }

    private void PrepareMovePaint()
    {
        _viewportBarPress?.Bar.RefreshDesignViewportTracking();
        RefreshSplitDividerPress();
        RefreshRevealCue();
        if (_selectionDrag is { Lease.IsActive: false }) { EndSelectionDrag(); }
        RetireIneligibleLayout();
        if (_layout is not { Latest: { } position } active) { return; }
        if (active.HasPublicClaim) { ValidatePublicProjection(active); }
        else if (active.HasPrivateClaim) { PreparePrivateMove(); }
        else { UpdateLayoutPreview(active, position); }
    }

    private bool CancelHeldMove(KeyEventArgs args, bool intercepted = false)
    {
        if (args is not { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false }
            || (args.Handled && !intercepted) || _layout is not { Gesture.IsActive: true }) { return false; }
        args.Handled = true;
        ClearLayoutPreview();
        return true;
    }

    private void UpdateLayoutPreview(LayoutGesture active, PointF position)
    {
        if (!CrossedLayoutThreshold(active, position)) { return; }
        active.Latest = position;
        if (active.HasPublicClaim)
        {
            UpdatePublicProjection(active, position);
            return;
        }
        var proposal = active.HasPrivateClaim ? ProposePrivateMove(active, position) : ProposeLayout(active, position);
        if (!ReferenceEquals(_layout, active)) { return; }
        if (!CanContinueLayout(active)) { ClearLayoutPreview(); return; }
        if (active.Edges == Edges.None)
        {
            var held = active.HeldMove;
            if (!proposal.Paint.HasValue) { active.HeldMove = null; }
            else if (held?.Location != proposal.Location || held?.Bounds != proposal.Bounds)
            {
                active.HeldMove = new(proposal.Location, proposal.Bounds, proposal.Snapped, _showing.Frame.PaintVersion);
            }
            else { active.HeldMove = held.Value with { Snapped = proposal.Snapped }; }
        }
        PublishLayoutPreview(active, proposal);
        if (active.ResizeBasis.HasValue)
        {
            if (!proposal.Paint.HasValue && proposal.Bounds != active.Bounds) { _status.Text = _projectionUnavailable; }
            else if (_status.Text == _projectionUnavailable) { _status.Text = string.Empty; }
        }
    }

    private static bool CrossedLayoutThreshold(LayoutGesture gesture, PointF position)
    {
        if (gesture.Started || gesture.Edges != Edges.None) { return true; }
        float dx = position.X - gesture.Start.X;
        float dy = position.Y - gesture.Start.Y;
        float threshold = MathF.Max(0, gesture.Control.Surface?.DragThreshold ?? 4);
        gesture.Started = dx * dx + dy * dy > threshold * threshold;
        return gesture.Started;
    }

    private void PublishLayoutPreview(LayoutGesture active, LayoutProposal proposal)
    {
        if (_overlay.Preview?.Bounds != proposal.Bounds)
        {
            if (_surface is { } surface)
            {
                surface.DamageOverlay(_overlay.Damage(_overlay.SelectionBounds(active.Control)));
                surface.DamageOverlay(_overlay.Damage(proposal.Bounds));
            }
            _overlay.Preview = (proposal.Bounds, active.Gesture);
        }
        _surface?.PresentMove(proposal.Paint);
    }

    private void ClearLayoutPreview()
    {
        bool moving = _layout is { Edges: Edges.None, Started: true };
        _layout = null;
        ClearLayoutPaint();
        if (moving) { _showing.Root.Router.ResolveCursor(); }
    }

    private void ClearLayoutPaint()
    {
        if (_overlay.Preview is not { } preview) { return; }
        _overlay.Preview = null;
        if (_surface is not { } surface) { return; }
        surface.PresentMove(null);
        surface.DamageOverlay(_overlay.Damage(preview.Bounds));
        if (_overlay.Selection is { } selected && SelectionOverlay.IsOnPreview(_original, selected))
        {
            surface.DamageOverlay(_overlay.Damage(SelectionOverlay.WindowBounds(selected)));
        }
    }

    private void CompleteLayout(LayoutGesture gesture, PointF position)
    {
        if (gesture.HasPublicClaim)
        {
            CompletePublicProjection(gesture, position);
            return;
        }
        if (gesture.ResizeBasis is { } resize)
        {
            CompleteCheckedResize(gesture, resize, position);
            return;
        }
        ClearLayoutPreview();
        if (!CanContinueLayout(gesture) || gesture.Start == position || !CrossedLayoutThreshold(gesture, position))
        {
            return;
        }

        if (!gesture.HasPrivateClaim && TryChangeParent(gesture, position)) { return; }
        if (!CanPosition(gesture.Control)) { return; }
        var proposal = gesture.HasPrivateClaim ? OrdinaryProposal(gesture, position) : ProposeLayout(gesture, position);
        if (proposal.Snapped || gesture.Latest == position && gesture.HeldMove is { Snapped: true })
        {
            // An older completed frame may still be handed off after this proposal was staged.
            if (gesture.HeldMove is not { } held || held.Location != proposal.Location || held.Bounds != proposal.Bounds ||
                _showing.Frame.PresentedPaintVersion <= held.StagedAfterPaint) { return; }
        }
        if ((gesture.HasPrivateClaim || proposal.Paint.HasValue) && proposal.Location == gesture.Location) { return; }
        var location = SnapshotProperty(gesture.Control, nameof(Control.Location));
        gesture.Control.Location = proposal.Location;
        if (!CanPosition(gesture.Control) || gesture.Control.Parent != gesture.Parent) { return; }
        _document.Record(gesture.Control, location.Member, location.Entry);
        var after = SnapshotProperty(gesture.Control, nameof(Control.Location));
        RecordEdit(session => session.RestoreValue(after, location), session => session.RestoreValue(location, after));
        Select(gesture.Control);
    }

    private ValueSnapshot SnapshotProperty(Control control, string name)
    {
        foreach (var member in Control.DesignInfo.Members)
        {
            if (member.Name == name && member is IDesignValue entry)
            {
                return Snapshot(control, member, entry);
            }
        }
        throw new InvalidOperationException("The base placement property is missing.");
    }

    private Edges ReadLayoutHandle(PointF point) =>
        Selection is { } selected ? _overlay.ResizeCornerAt(selected, point) &
            (_group.Length == 0 ? ResizeEdges(selected) : _overlay.ResizeEdges) : Edges.None;

    private bool HitsLayoutHandle(PointF point) =>
        Selection is { } selected && _overlay.ResizeCornerAt(selected, point) != Edges.None;

    private Cursor? LayoutCursorAt(PointF point, bool captured)
    {
        if (_layout is { Edges: Edges.None, Started: true, Gesture.IsActive: true }) { return Cursor.Move; }
        if (captured) { return null; }
        return (_layout?.Edges ?? ReadLayoutHandle(point)) switch
        {
            Edges.Left | Edges.Top or Edges.Right | Edges.Bottom => Cursor.ResizeTopLeftBottomRight,
            Edges.Left | Edges.Bottom or Edges.Right | Edges.Top => Cursor.ResizeTopRightBottomLeft,
            Edges.Left or Edges.Right => Cursor.ResizeHorizontal,
            Edges.Top or Edges.Bottom => Cursor.ResizeVertical,
            _ => null,
        };
    }

    private static RectangleF DraggedBounds(LayoutGesture gesture, PointF point)
        => DraggedBounds(gesture.Bounds, gesture.Start, point, gesture.Edges);

    private LayoutProposal ProposeLayout(LayoutGesture gesture, PointF position)
    {
        if (gesture.Edges == Edges.None)
        {
            var scale = gesture.Scale;
            var shift = new Point(LayoutRounding.PhysicalEdge((double)position.X - gesture.Start.X, scale),
                LayoutRounding.PhysicalEdge((double)position.Y - gesture.Start.Y, scale));
            var snapped = SnapMoveShift(gesture, shift);
            if (snapped != shift && ProposeSnappedMove(gesture, snapped) is { } aligned) { return aligned with { Snapped = true }; }
            if (TranslateMove(gesture, shift) is { } translated) { return translated; }
        }
        var ordinary = OrdinaryProposal(gesture, position);
        if (gesture.Edges != Edges.None) { return ProposeResize(gesture, ordinary, position); }
        gesture.Projection ??= new();
        if (gesture.Projection.Build(gesture.Control, ordinary.Location) is not { } geometry) { return ordinary; }
        return RenderedProposal(gesture, ordinary.Location, geometry);
    }

    private static LayoutProposal? TranslateMove(LayoutGesture gesture, Point shift)
    {
        if (!gesture.Control.TryDesignMove(shift, out var location, out var physical)) { return null; }
        var scale = gesture.Scale;
        var exact = new RectangleF(physical.X / scale, physical.Y / scale, physical.Width / scale, physical.Height / scale);
        bool editorHover = gesture.Control is TextField { UsesSettledEditorMove: true };
        return new(exact, location, new DesignMovePaint(gesture.Control, shift, RebaseChildHover: editorHover));
    }

    private static LayoutProposal OrdinaryProposal(LayoutGesture gesture, PointF position)
    {
        var bounds = DraggedBounds(gesture, position);
        var location = new PointF(gesture.Location.X + bounds.X - gesture.Bounds.X, gesture.Location.Y + bounds.Y - gesture.Bounds.Y);
        return new(bounds, location, null);
    }

    private static LayoutProposal RenderedProposal(LayoutGesture gesture, PointF location, DesignMoveGeometry geometry)
    {
        var projected = geometry.Bounds(gesture.Control);
        var scale = gesture.Scale;
        var bounds = new RectangleF(projected.X / scale, projected.Y / scale, projected.Width / scale, projected.Height / scale);
        return new(bounds, location,
            new DesignMovePaint(gesture.Control, Point.Empty, geometry,
                RebaseChildHover: geometry.ItemResize is not null || geometry.EditorResize(gesture.Control) is not null));
    }

    private readonly record struct LayoutProposal(RectangleF Bounds, PointF Location, DesignMovePaint? Paint,
        SizeF? ResizeSize = null, bool RebaseResizeAnchor = false, bool Snapped = false);

    private readonly record struct HeldMoveProposal(PointF Location, RectangleF Bounds, bool Snapped, ulong StagedAfterPaint);

    private sealed record LayoutGesture(DesignPointerGesture Gesture, Control Control, Control Parent, PointF Start,
        RectangleF Bounds, PointF Location, Edges Edges, int Attachment, Rectangle Physical, float Scale)
    {
        internal bool Started;
        internal PointF? Latest;
        internal HeldMoveProposal? HeldMove;
        internal Control.DesignProjection? Projection;
        internal ResizePair? ResizeBasis;
        internal int ResizeRevision;
        internal TableCellResizeBasis? CellResizeBasis;
        internal bool HasPublicClaim;
        internal DesignLayoutRegistration? PublicRegistration;
        internal PublicProjection? PublicPreview;
        internal bool HasPrivateClaim;
        internal MoveProjectionClaim? PrivateClaim;
        internal MoveProjectionBasis? PrivateBasis;
    }
}
