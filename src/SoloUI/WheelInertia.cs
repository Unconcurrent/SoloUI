using SoloUI.Platform;

namespace SoloUI;

// One surface owns its routed movement. Native state supplies admission and invalidation, never the scroll target.
internal sealed class WheelInertia(InputRouter router, SurfaceRoot surface)
{
    private ScrollMomentumAxis _horizontal, _vertical;
    private UITimer? _timer;
    private WindowHost? _host;
    private WheelInput _release;
    private long _lastTick;

    internal void Observe(WindowHost host, in WheelInput input, InputRouter.ScrollRecipient horizontal,
        InputRouter.ScrollRecipient vertical, (float X, float Y) consumed, (float X, float Y) travel)
    {
        var finger = input.Finger;
        if (!ReferenceEquals(_host, host) || !ReferenceEquals(_release.Finger.Sequence, finger.Sequence)
            || _release.Finger.Revision != finger.Revision)
        {
            Cancel();
            _host = host;
        }

        var time = host.Application.Time;
        var now = time.GetTimestamp();
        if (time.GetElapsedTime(finger.Arrival, now) > ScrollMomentum.SampleWindow)
        {
            Cancel();
            return;
        }

        _release = input;
        if ((finger.Motion & WheelAxes.Horizontal) != 0)
        {
            _horizontal.Sample(time, input.Timestamp, horizontal, consumed.X, travel.X);
        }
        if ((finger.Motion & WheelAxes.Vertical) != 0)
        {
            _vertical.Sample(time, input.Timestamp, vertical, consumed.Y, travel.Y);
        }
        if ((finger.Stop & WheelAxes.Horizontal) != 0) { _horizontal.Release(time, finger.StopTimestamp); }
        if ((finger.Stop & WheelAxes.Vertical) != 0) { _vertical.Release(time, finger.StopTimestamp); }
        if ((_horizontal.IsMoving || _vertical.IsMoving) && _timer?.IsRunning != true)
        {
            _lastTick = now;
            if (_timer is null)
            {
                _timer = new UITimer(surface.Root) { Interval = ScrollMomentum.TickInterval };
                _timer.Tick += Tick;
            }
            _timer.Start();
        }
    }

    internal void InterruptContinuation()
    {
        if (_horizontal.IsReleased) { _horizontal = default; }
        if (_vertical.IsReleased) { _vertical = default; }
        _timer?.Stop();
    }

    internal void Cancel()
    {
        _timer?.Stop();
        _host = null;
        _release = default;
        _horizontal = _vertical = default;
    }

    internal void Forget(Control control)
    {
        if (Below(_horizontal.Recipient.Owner, control)) { _horizontal = default; }
        if (Below(_vertical.Recipient.Owner, control)) { _vertical = default; }
        if (!_horizontal.IsMoving && !_vertical.IsMoving) { _timer?.Stop(); }
    }

    internal void Revalidate()
    {
        if (!IsAttached(_horizontal.Recipient)) { _horizontal = default; }
        if (!IsAttached(_vertical.Recipient)) { _vertical = default; }
        if (!_horizontal.IsMoving && !_vertical.IsMoving) { _timer?.Stop(); }
    }

    private static bool IsAttached(InputRouter.ScrollRecipient recipient) =>
        recipient.Owner is { CanTakeInput: true } owner && owner.Attachment == recipient.Attachment;

    private static bool Below(Control? candidate, Control ancestor)
    {
        for (; candidate is not null; candidate = candidate.Parent)
        {
            if (candidate == ancestor) { return true; }
        }
        return false;
    }

    private bool CanTick(WindowHost host) => _release.Finger.IsCurrent && surface.Host == host && !host.IsRetiring
        && !host.IsRouteSuspended && !surface.Owner.IsModalBlocked
        && surface.Owner.ActiveDesignSurface is null;

    private ValueTask Tick(object sender, EventArgs args)
    {
        if (_host is not { } host || !CanTick(host))
        {
            Cancel();
            return default;
        }

        long now = host.Application.Timestamp;
        double elapsed = host.Application.Time.GetElapsedTime(_lastTick, now).TotalSeconds;
        if (elapsed <= 0) { return default; }
        _lastTick = now;
        if (host.Input.Count != 0) { return default; }
        double seconds = Math.Min(elapsed, 2 * ScrollMomentum.TickInterval.TotalSeconds);
        var x = Next(ref _horizontal, seconds);
        var y = Next(ref _vertical, seconds);
        var horizontal = _horizontal.Recipient.Owner;
        var vertical = _vertical.Recipient.Owner;
        if (x != 0 && y != 0 && horizontal == vertical && horizontal is not null)
        {
            Deliver(host, now, horizontal, x, y);
        }
        else
        {
            if (x != 0 && horizontal is not null) { Deliver(host, now, horizontal, x, 0); }
            if (y != 0 && vertical is not null && CanTick(host) && host.Input.Count == 0
                && router.CanContinueWheel(_vertical.Recipient, _release.Position))
            {
                Deliver(host, now, vertical, 0, y);
            }
        }

        if (!CanTick(host))
        {
            Cancel();
        }
        else if (!_horizontal.IsMoving && !_vertical.IsMoving)
        {
            _timer?.Stop();
        }
        return default;
    }

    private float Next(ref ScrollMomentumAxis axis, double seconds)
    {
        if (axis.IsMoving && router.CanContinueWheel(axis.Recipient, _release.Position))
        {
            return axis.Next(seconds);
        }
        if (axis.IsMoving) { axis = default; }
        return 0;
    }

    private void Deliver(WindowHost host, long now, Control target, float x, float y)
    {
        var input = new WheelInput(_release.Position, x, y, _release.Unit, _release.Modifiers, now,
            InputOrigin.None, _release.DeviceKind, _release.Finger, IsInertial: true);
        var finished = router.RouteWheelContinuation(host, input, target);
        if (x != 0 && finished.HorizontalFinished) { _horizontal = default; }
        if (y != 0 && finished.VerticalFinished) { _vertical = default; }
    }
}
