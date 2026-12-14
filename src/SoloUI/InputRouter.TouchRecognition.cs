using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private static readonly TimeSpan _touchHoldDelay = TimeSpan.FromMilliseconds(500);
    private UITimer? _touchHoldTimer;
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
        if (contact.Hold.Control is null) { return; }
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
            if (contact.Hold.Control is not null) { next = Math.Min(next, contact.HoldDue); }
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
            if (!Tracked(contact) || contact.Hold.Control is null || contact.HoldDue > now) { continue; }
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
