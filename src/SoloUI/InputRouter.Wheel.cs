using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private WheelInertia? _wheelInertia;
    private WheelInput _wheelInput;
    private ScrollRecipient _wheelRecipient, _wheelHorizontal, _wheelVertical;
    private (float X, float Y) _wheelScrolled, _wheelRecipientTravel;
    private Control? _inertialWheelTarget;
    private ScrollRecipient _inertialWheelRecipient;
    private uint _wheelInterruption, _inertialWheelAdmission;
    private bool _isWheelContinuation;

    // Delivery authority can expire while the handler still owns the ordinary parked route.
    internal bool CanDeliver(int route) => IsCurrent(route) && (_kind != WindowInputKind.Wheel || CanDeliverWheel());

    private bool CanDeliverWheel() => !_isWheelContinuation ||
        (_inertialWheelAdmission == _wheelInterruption && _wheelInput.Finger.IsCurrent && InertialWheelOwnerIsLive());

    private bool InertialWheelOwnerIsLive() => _inertialWheelRecipient.Owner is { } owner &&
        owner.Attachment == _inertialWheelRecipient.Attachment && CanReceive(owner);

    internal void InterruptWheelContinuation() => _wheelInterruption++;

    private void BeginWheel(WheelInput input)
    {
        _wheelInput = input;
        _wheelArgs.Reset(input);
        _wheelRecipient = _wheelHorizontal = _wheelVertical = default;
        _wheelScrolled = _wheelRecipientTravel = default;
        var continuation = _inertialWheelTarget;
        _isWheelContinuation = continuation is not null;
        _inertialWheelRecipient = continuation is not null ? new(continuation, continuation.Attachment) : default;
        _inertialWheelAdmission = _wheelInterruption;
        if (!_isWheelContinuation)
        {
            if (!input.Finger.IsCurrent || _routeDesigner is not null) { CancelScrollMomentum(); }
            else
            {
                _touchPanMomentum?.Cancel();
                if (input.Finger.Motion != WheelAxes.None) { _wheelInertia?.InterruptContinuation(); }
            }
        }

        if (input.Finger.Sequence is not null && input.DeltaX == 0 && input.DeltaY == 0)
        {
            _phase = RoutePhase.Done;
            return;
        }

        int route = _routeId;
        if (_routeDesigner is { } design && _routeHost is { } host && CanRevealViewport(design, route))
        {
            host.Frame.SettleCurrentLayout(_surface);
            if (!IsCurrent(route)) { _phase = RoutePhase.Done; return; }
        }
        var target = continuation ?? HitTest(input.Position);
        // Disabled descendants can pass under the pointer during a scroll.
        while (target is not null && !target.IsEnabledInTree) { target = target.Parent; }
        if (target is null)
        {
            _phase = RoutePhase.Done;
            return;
        }

        BuildRoute(target);
        _phase = RoutePhase.WheelRoute;
        _step = 0;
    }

    private ValueTask StepWheelRoute()
    {
        if (_wheelInput.Finger.IsCurrent || _isWheelContinuation)
        {
            RecordWheelRecipient();
        }

        if (_deliveredToDesigner)
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (_step == 0 && _routeDesigner is { } design)
        {
            _deliveredToDesigner = true;
            int route = _routeId;
            if (CanRevealViewport(design, route)) { RevealViewports(design, route); }
            return IsCurrent(route) ? design.Deliver(_wheelArgs, _surface) : default;
        }

        if (_step < _route.Count && !_wheelArgs.Handled)
        {
            var control = _route[_step++];
            if (CanReceive(control))
            {
                if (_wheelInput.Finger.IsCurrent || _isWheelContinuation) { _wheelRecipient = new(control, control.Attachment); }
                return control.DeliverWheelAsync(_wheelArgs, Stamp);
            }
        }

        _phase = RoutePhase.Done;
        return default;
    }

    private void RecordWheelRecipient()
    {
        var scrolled = _wheelArgs.Scrolled;
        if (_wheelHorizontal.Owner is null && scrolled.X != _wheelScrolled.X)
        {
            _wheelHorizontal = _wheelRecipient;
            _wheelRecipientTravel.X = scrolled.X - _wheelScrolled.X;
        }
        if (_wheelVertical.Owner is null && scrolled.Y != _wheelScrolled.Y)
        {
            _wheelVertical = _wheelRecipient;
            _wheelRecipientTravel.Y = scrolled.Y - _wheelScrolled.Y;
        }
        _wheelScrolled = scrolled;
        _wheelRecipient = default;
    }

    private void EndWheel(bool failed)
    {
        var input = _wheelInput;
        _wheelInput = default;
        if (!failed && _routeHost?.Native is IScrollChain chain && !_isWheelContinuation)
        {
            chain.FinishWheel(input, _wheelArgs);
        }
        if (failed || _routeHost?.IsRouteSuspended == true || _routeDesigner is not null)
        {
            CancelScrollMomentum();
        }
        else if (!_isWheelContinuation && input.Finger.IsCurrent && _routeHost is { } host)
        {
            _wheelInertia ??= new(this, _surface);
            _wheelInertia.Observe(host, input, _wheelHorizontal, _wheelVertical, _wheelScrolled, _wheelRecipientTravel);
        }
        _wheelRecipient = _wheelHorizontal = _wheelVertical = default;
        _inertialWheelRecipient = default;
    }

    internal void CancelScrollMomentum()
    {
        InterruptWheelContinuation();
        _wheelInertia?.Cancel();
        _touchPanMomentum?.Cancel();
    }

    private void RevalidateScrollMomentum()
    {
        if (_isWheelContinuation && !InertialWheelOwnerIsLive()) { InterruptWheelContinuation(); }
        _wheelInertia?.Revalidate();
        _touchPanMomentum?.Revalidate();
    }

    internal bool CanContinueWheel(ScrollRecipient recipient, PointF position) =>
        recipient.Owner is { } owner && owner.Attachment == recipient.Attachment && CanReceive(owner)
        && HitTest(_pointerInside ? _lastPointer : position) is { } current && IsInside(current, owner);

    internal (bool HorizontalFinished, bool VerticalFinished) RouteWheelContinuation(
        WindowHost host, in WheelInput input, Control target)
    {
        _inertialWheelTarget = target;
        try
        {
            host.Application.RouteWheelContinuation(host, input);
            return (_wheelScrolled.X == 0 || _wheelArgs.DeltaX != 0, _wheelScrolled.Y == 0 || _wheelArgs.DeltaY != 0);
        }
        finally
        {
            _inertialWheelTarget = null;
        }
    }

    internal readonly record struct ScrollRecipient(Control? Owner, int Attachment);
}
