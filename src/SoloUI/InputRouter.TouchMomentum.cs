using System.Drawing;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private TouchPanMomentum? _touchPanMomentum;

    private struct PanConsumption
    {
        internal ScrollRecipient Horizontal, Vertical;
        internal PointF Travel;

        internal readonly bool HasEligibleRecipient =>
            Horizontal.Owner?.SupportsTouchPanMomentum == true || Vertical.Owner?.SupportsTouchPanMomentum == true;

        internal void Observe(Control owner, PointF consumed)
        {
            if (Horizontal.Owner is null && consumed.X != 0)
            {
                Horizontal = new(owner, owner.Attachment);
                Travel.X = consumed.X;
            }
            if (Vertical.Owner is null && consumed.Y != 0)
            {
                Vertical = new(owner, owner.Attachment);
                Travel.Y = consumed.Y;
            }
        }
    }

    private sealed class TouchPanMomentum(InputRouter router)
    {
        private WindowHost? _host;
        private UITimer? _timer;
        private long _contact, _lastTick;
        private ScrollMomentumAxis _horizontal, _vertical;

        internal void Observe(WindowHost host, long contact, long timestamp, PointF requested, PointF consumed, PanConsumption first)
        {
            if (_contact != contact || _host != host)
            {
                Cancel();
                _contact = contact;
                _host = host;
            }

            var time = host.Application.Time;
            if (requested.X != 0)
            {
                _horizontal.Sample(time, timestamp, Eligible(first.Horizontal), consumed.X, first.Travel.X);
            }
            if (requested.Y != 0)
            {
                _vertical.Sample(time, timestamp, Eligible(first.Vertical), consumed.Y, first.Travel.Y);
            }
        }

        internal void End(long contact, long timestamp, bool completed)
        {
            if (_contact != contact || _host is not { } host) { return; }
            var time = host.Application.Time;
            long now = time.GetTimestamp();
            if (!completed || !CanTick(host) || time.GetElapsedTime(timestamp, now) > ScrollMomentum.SampleWindow)
            {
                Cancel();
                return;
            }

            _horizontal.Release(time, timestamp, directTouch: true);
            _vertical.Release(time, timestamp, directTouch: true);
            if (!_horizontal.IsMoving && !_vertical.IsMoving)
            {
                Cancel();
                return;
            }

            _lastTick = now;
            if (_timer is null)
            {
                _timer = new(router._surface.Root) { Interval = ScrollMomentum.TickInterval };
                _timer.Tick += Tick;
            }
            _timer.Start();
        }

        internal void Cancel()
        {
            _timer?.Stop();
            _host = null;
            _contact = 0;
            _horizontal = _vertical = default;
        }

        internal void Forget(Control root)
        {
            if (_horizontal.Recipient.Owner is { } horizontal && IsInside(horizontal, root)) { _horizontal = default; }
            if (_vertical.Recipient.Owner is { } vertical && IsInside(vertical, root)) { _vertical = default; }
            ReleaseEmptyRoute();
        }

        internal void Revalidate()
        {
            if (Eligible(_horizontal.Recipient).Owner is null) { _horizontal = default; }
            if (Eligible(_vertical.Recipient).Owner is null) { _vertical = default; }
            ReleaseEmptyRoute();
        }

        private void ReleaseEmptyRoute()
        {
            if (_horizontal.Recipient.Owner is null && _vertical.Recipient.Owner is null) { Cancel(); }
        }

        private ScrollRecipient Eligible(ScrollRecipient recipient) =>
            recipient.Owner is { SupportsTouchPanMomentum: true } owner && owner.Attachment == recipient.Attachment &&
            router.CanReceive(owner) ? recipient : default;

        private bool CanTick(WindowHost host) => router._surface.Host == host && !host.IsRetiring && !host.IsRouteSuspended &&
            router._contacts is not { Count: > 0 } && !router._surface.Owner.IsModalBlocked &&
            router._surface.Owner.ActiveDesignSurface is null;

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
            float x = Next(ref _horizontal, seconds);
            float y = Next(ref _vertical, seconds);
            var horizontal = _horizontal.Recipient;
            var vertical = _vertical.Recipient;
            if (x != 0 && y != 0 && horizontal == vertical)
            {
                var remaining = Deliver(host, horizontal, new(x, y));
                if (remaining.X != 0) { _horizontal = default; }
                if (remaining.Y != 0) { _vertical = default; }
            }
            else
            {
                if (x != 0 && Deliver(host, horizontal, new(x, 0)).X != 0) { _horizontal = default; }
                if (y != 0 && Deliver(host, vertical, new(0, y)).Y != 0) { _vertical = default; }
            }
            if (!CanTick(host) || (!_horizontal.IsMoving && !_vertical.IsMoving)) { Cancel(); }
            return default;
        }

        private float Next(ref ScrollMomentumAxis axis, double seconds)
        {
            if (axis.IsMoving && Eligible(axis.Recipient).Owner is not null) { return axis.Next(seconds); }
            axis = default;
            return 0;
        }

        private PointF Deliver(WindowHost host, ScrollRecipient recipient, PointF remaining)
        {
            for (var current = Eligible(recipient).Owner; current is not null && remaining != PointF.Empty; current = current.Parent)
            {
                if (_host != host || !CanTick(host) || host.Input.Count != 0 || !router.CanReceive(current)) { break; }
                if (current.SupportsTouchPanMomentum) { remaining = current.ConsumeTouchPan(remaining); }
            }
            if (remaining != PointF.Empty && _host == host && CanTick(host) && host.Input.Count == 0 &&
                Eligible(recipient).Owner is not null && host.Native is Platform.IScrollChain chain)
            {
                return chain.ContinuePan(remaining);
            }
            return remaining;
        }
    }
}
