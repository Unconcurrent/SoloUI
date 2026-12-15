using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private sealed class DesignPan(Contact first, Contact second, DesignSurface designer)
    {
        internal readonly Contact First = first;
        internal readonly Contact Second = second;
        internal readonly DesignSurface Designer = designer;
        internal readonly float Distance = Math.Max(1, DistanceBetween(first.Position, second.Position));
        internal readonly float Zoom = Math.Max(1, designer.View.Zoom);
        internal readonly PointF Anchor = designer.ToContent(Midpoint(first.Position, second.Position));
        internal PointF Last = Midpoint(first.Position, second.Position);
        internal bool Zooming;
    }

    internal bool ClaimsBrowserTouch(PointF position)
    {
        // Pointer down precedes touchstart. Once the designer has paired the contacts,
        // keep the browser from cancelling them to begin its own pinch gesture.
        if (_contacts is { } contacts)
        {
            foreach (var contact in contacts.Values)
            {
                if (contact.Chrome is not null || contacts.Count > 1 && contact.DesignPan is not null) { return true; }
            }
        }
        if (TouchHit(position) is not { } hit) { return false; }
        var point = DesignerView()?.ToContent(position) ?? position;
        if (DesignerView()?.LayoutCursor?.Invoke(point, false) is not null) { return true; }
        if (LiftOwner(hit).Control is not null) { return true; }
        // A finger on a designed control selects, moves or resizes it; only the bare window is left to the page.
        if (_surface.Owner.ActiveDesignSurface is { } designer && hit != _surface.Root &&
            designer.AcceptsControlInput?.Invoke(hit) != true)
        {
            return true;
        }
        for (Control? control = hit; control is not null; control = control.Parent)
        {
            var local = new PointF(point.X - control.WindowOrigin.X, point.Y - control.WindowOrigin.Y);
            if ((control.TouchGesturesAt(local) & (TouchGestures.Drag | TouchGestures.Pan | TouchGestures.Magnify)) != 0)
            {
                return true;
            }
        }
        return false;
    }

    private DesignSurface? DesignerView() => _surface.Root is Window window ? window.ActiveDesignSurface : null;

    private void BeginRoutedPointer(in WindowInput input, WindowInputQueue queue)
    {
        if (DesignerView() is { View.IsZoomed: true } view)
        {
            BeginPointer(input.Pointer with { Position = view.ToContent(input.Pointer.Position) }, default);
        }
        else { BeginPointer(input.Pointer, queue.IntermediatePoints(input)); }
    }

    private void BeginRoutedWheel(in WheelInput input) => BeginWheel(DesignerView() is { View.IsZoomed: true } view
        ? input with { Position = view.ToContent(input.Position) } : input);

    internal void ReframeDesignerPointer(DesignSurface.Viewport previous, DesignSurface.Viewport next, Size pixels, float scale)
    {
        if (!_pointerInside) { return; }
        _lastPointer = next.ToContent(previous.ToView(_lastPointer, pixels, scale), pixels, scale);
        RequestHoverRefresh();
    }

    private void BeginDesignTouch(Contact contact, DesignSurface designer)
    {
        contact.Designer = designer;
        if (_contacts is not { } contacts || _surface.Host is not { } host) { return; }
        if (contacts.Count > 1)
        {
            Contact? primary = null;
            foreach (var other in contacts.Values.ToArray())
            {
                if (!other.DesignActive) { continue; }
                SettleDesignTouch(other, completed: false);
                primary ??= other;
            }
            if (primary is not null && Tracked(primary) && Tracked(contact) && primary.Designer == designer &&
                CanRevealDesignViewport(designer, _routeId))
            {
                primary.DesignPan = contact.DesignPan = new(primary, contact, designer);
            }
            return;
        }
        contact.DesignActive = true;
        contact.DesignLease = new(designer, host, () => contact.DesignActive);
        DeliverDesignTouch(contact, TouchGesturePhase.Started, PointF.Empty);
    }

    private void MoveDesignPan(DesignPan pan)
    {
        var center = Midpoint(pan.First.Position, pan.Second.Position);
        var delta = Difference(pan.Last, center);
        pan.Last = center;
        int route = _routeId;
        if (!CanRevealDesignViewport(pan.Designer, route) || _routeHost is not { } host) { return; }
        float distance = DistanceBetween(pan.First.Position, pan.Second.Position);
        pan.Zooming |= MathF.Abs(distance - pan.Distance) >= _touchSlop;
        if (pan.Zooming || pan.Zoom > 1)
        {
            float zoom = pan.Zooming ? pan.Zoom * distance / pan.Distance : pan.Zoom;
            pan.Designer.PanAndZoom(zoom, pan.Anchor, center);
            return;
        }
        if (delta == PointF.Empty) { return; }
        host.Frame.SettleCurrentLayout(_surface);
        if (!IsCurrent(route) || TouchHit(center) is not { IsEnabledInTree: true } target) { return; }
        BuildRoute(target);
        _wheelArgs.Reset(new(center, delta.X, delta.Y, WheelUnit.Pixels, KeyModifiers.None, host.Application.Timestamp, default));
        RevealViewports(pan.Designer, route);
    }

    private void SettleDesignTouch(Contact contact, bool completed)
    {
        try
        {
            DeliverDesignTouch(contact, completed ? TouchGesturePhase.Completed : TouchGesturePhase.Cancelled, PointF.Empty);
        }
        finally { contact.DesignActive = false; }
    }

    private void DeliverDesignTouch(Contact contact, TouchGesturePhase phase, PointF delta)
    {
        if (!contact.DesignActive || contact.DesignLease is not { IsActive: true } lease ||
            contact.Designer is not { } design) { return; }
        var viewport = DesignerView();
        var start = viewport?.ToContent(contact.Down.Position) ?? contact.Down.Position;
        var position = viewport?.ToContent(contact.Position) ?? contact.Position;
        var previous = Difference(contact.Position, delta);
        var movement = Difference(position, viewport?.ToContent(previous) ?? previous);
        var previousOrigin = _touchOrigin;
        var delivering = _deliveringTouch;
        _deliveringTouch = true;
        _touchOrigin = phase == TouchGesturePhase.Cancelled ? InputOrigin.None : contact.Down.Origin;
        try
        {
            using var execution = EnterExecution(_routeId);
            design.TouchInput?.Invoke(_surface, lease, new(TouchGestures.Drag, phase, contact.Id, 0, start, position, movement, 1));
        }
        finally
        {
            _touchOrigin = previousOrigin;
            _deliveringTouch = delivering;
        }
    }
}
