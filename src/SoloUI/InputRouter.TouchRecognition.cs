using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private static readonly TimeSpan _touchHoldDelay = TimeSpan.FromMilliseconds(500);
    private UITimer? _touchHoldTimer;
    private TouchInput? _lifted;
    private TouchTarget _magnifyOwner;
    private PointF _magnifyAnchor;
    private float _magnifyScale;
    private DesignSurface? _designerMagnify;
    private float _designerInitialZoom;
    private PointF _designerMagnifyContent;

    private void ArmTouchHold(Contact contact, Control hit)
    {
        if (_surface.Host is not { } host) { return; }
        contact.Hold = TouchOwner(hit, TouchGestures.Hold, contact.Down.Position);
        contact.Lift = LiftOwner(hit);
        // The inner claim wins the hold. On one control the drag wins: its menu stays reachable from the keyboard and mouse.
        if (contact.Lift.Control is { } lift && contact.Hold.Control is { } menu && lift != menu && IsInside(menu, lift))
        {
            contact.Lift = default;
        }
        else if (contact.Lift.Control is not null) { contact.Hold = default; }
        if (contact.Hold.Control is null && contact.Lift.Control is null) { return; }
        var app = host.Application;
        contact.HoldDue = app.Timestamp + (long)(_touchHoldDelay.TotalSeconds * app.Time.TimestampFrequency);
        if (_touchHoldTimer?.IsRunning != true) { ScheduleTouchHold(); }
    }

    private void ScheduleTouchHold()
    {
        if (_surface.Host is not { } host || _contacts is not { } contacts) { return; }
        long next = long.MaxValue;
        foreach (var contact in contacts.Values)
        {
            if (contact.Hold.Control is not null || contact.Lift.Control is not null) { next = Math.Min(next, contact.HoldDue); }
        }
        if (next == long.MaxValue) { return; }
        long now = host.Application.Timestamp;
        if (next <= now)
        {
            QueueTouchHold(now);
            return;
        }
        var timer = _touchHoldTimer ??= CreateTouchHoldTimer();
        timer.Interval = host.Application.Time.GetElapsedTime(now, next);
        timer.Start();
    }

    private UITimer CreateTouchHoldTimer()
    {
        var timer = new UITimer(_surface.Root);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_surface.Host is { } host) { QueueTouchHold(host.Application.Timestamp); }
            return default;
        };
        return timer;
    }

    private void QueueTouchHold(long now)
    {
        if (_surface.Host is not { } host) { return; }
        host.Input.Enqueue(new WindowInput
        {
            Kind = WindowInputKind.Touch,
            Touch = new(TouchInputKind.HoldElapsed, default, default, now, default),
        });
        host.Application.Wake();
    }

    private void DeliverDueHolds(long now)
    {
        if (_contacts is not { } contacts) { return; }
        foreach (var contact in contacts.Values.ToArray())
        {
            if (!Tracked(contact) || contact.HoldDue > now) { continue; }
            if (contact.Lift.Control is not null)
            {
                LiftTouch(contact);
                continue;
            }
            if (contact.Hold.Control is null) { continue; }
            var target = contact.Hold;
            contact.Hold = default;
            if (!Live(target)) { continue; }
            contact.Pan = default;
            StopSingle(contact, TouchGesturePhase.Cancelled);
            if (!Tracked(contact) || !Live(target)) { continue; }
            contact.Owner = target;
            contact.Gesture = TouchGestures.Hold;
            EmitSingle(contact, TouchGesturePhase.Started, PointF.Empty);
        }
        ScheduleTouchHold();
    }

    // A drag source is a control with a drag behavior; a finger held still on one lifts it.
    private TouchTarget LiftOwner(Control hit)
    {
        for (Control? current = hit; current is not null; current = current.Parent)
        {
            if (CanReceive(current) && current.HasDragBehavior) { return new(current); }
        }
        return default;
    }

    // The held finger becomes the left button of a pointer: its press, moves and release travel the pointer route, so a
    // drag source written for the mouse starts, tracks and drops the same drag. The contact stops being a touch gesture.
    private void LiftTouch(Contact contact)
    {
        var lift = contact.Lift;
        contact.Lift = default;
        contact.Pan = default;
        if (!Live(lift) || _lifted is not null || _surface.Host is not { } host) { return; }
        StopSingle(contact, TouchGesturePhase.Cancelled);
        if (!Tracked(contact) || !Live(lift) || _contacts is not { } contacts) { return; }
        contacts.Remove(contact.Down.Key);
        _lifted = contact.Down;
        QueueLiftedPointer(host, PointerInputKind.Move, contact.Position, PointerButton.None, PointerButtons.None, default);
        QueueLiftedPointer(host, PointerInputKind.Down, contact.Position, PointerButton.Left, PointerButtons.Left, contact.Down.Origin);
        host.Native?.TouchLifted();
    }

    private void RouteLiftedTouch(TouchInput lifted, in TouchInput input)
    {
        if (_surface.Host is not { } host) { return; }
        if (input.Kind == TouchInputKind.Move)
        {
            QueueLiftedPointer(host, PointerInputKind.Move, input.Position, PointerButton.None, PointerButtons.Left, default);
            return;
        }
        _lifted = null;
        if (input.Kind == TouchInputKind.Up)
        {
            QueueLiftedPointer(host, PointerInputKind.Up, input.Position, PointerButton.Left, PointerButtons.None, default);
        }
        else { host.Input.Enqueue(new WindowInput { Kind = WindowInputKind.PointerCaptureLost }); }
        // A finger leaves nothing hovered behind it.
        QueueLiftedPointer(host, PointerInputKind.Leave, input.Kind == TouchInputKind.Up ? input.Position : lifted.Position,
            PointerButton.None, PointerButtons.None, default);
    }

    // A second finger, or the loss of the surface, ends the lifted press without a release.
    private void CancelLiftedTouch()
    {
        if (_lifted is not { } lifted) { return; }
        RouteLiftedTouch(lifted, lifted with { Kind = TouchInputKind.Cancel });
    }

    private static void QueueLiftedPointer(WindowHost host, PointerInputKind kind, PointF position, PointerButton button,
        PointerButtons buttons, InputOrigin origin)
    {
        host.Input.EnqueuePointer(new(kind, position, button, buttons, KeyModifiers.None, host.Application.Timestamp, origin,
            PointerDeviceKind.Unknown));
        host.Application.Wake();
    }

    private void RouteMagnify(in TouchInput input)
    {
        if (input.Kind == TouchInputKind.MagnifyStart)
        {
            EndMagnify(TouchGesturePhase.Cancelled);
            if (DesignerView() is { } design)
            {
                if (CanRevealDesignViewport(design, _routeId))
                {
                    _designerMagnify = design;
                    _designerInitialZoom = Math.Max(1, design.View.Zoom);
                    _designerMagnifyContent = design.ToContent(input.Position);
                    _magnifyAnchor = input.Position;
                    _magnifyScale = 1;
                }
                return;
            }
            if (TouchHit(input.Position) is not { } hit) { return; }
            _magnifyOwner = TouchOwner(hit, TouchGestures.Magnify, input.Position);
            _magnifyAnchor = input.Position;
            _magnifyScale = 1;
            EmitMagnify(_magnifyOwner, TouchGesturePhase.Started);
        }
        else if (input.Kind == TouchInputKind.MagnifyEnd) { EndMagnify(TouchGesturePhase.Completed); }
        else if (input.Kind == TouchInputKind.MagnifyCancel) { EndMagnify(TouchGesturePhase.Cancelled); }
        else if (float.IsFinite(input.Magnification) && input.Magnification > 0)
        {
            _magnifyScale = Math.Clamp(_magnifyScale * input.Magnification, 0.001f, 1000f);
            if (_designerMagnify is { } design && CanRevealDesignViewport(design, _routeId))
            {
                design.PanAndZoom(_designerInitialZoom * _magnifyScale, _designerMagnifyContent, _magnifyAnchor);
            }
            else if (Live(_magnifyOwner)) { EmitMagnify(_magnifyOwner, TouchGesturePhase.Updated); }
        }
    }

    private void EndMagnify(TouchGesturePhase phase)
    {
        var target = _magnifyOwner;
        _magnifyOwner = default;
        _designerMagnify = null;
        EmitMagnify(target, phase);
    }

    private void EmitMagnify(TouchTarget target, TouchGesturePhase phase) =>
        EmitTouch(target, new(TouchGestures.Magnify, phase, 0, 0, _magnifyAnchor, _magnifyAnchor, PointF.Empty, _magnifyScale),
            InputOrigin.None);
}
