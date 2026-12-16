using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

/// <content>
/// A drag held near an edge of a scrolling area scrolls it, so a drop can reach content that is out of view. The drag may
/// come from a mouse, a finger or another program; the scrolling is the same on every backend.
/// </content>
internal sealed partial class InputRouter
{
    // The band is wide enough for a fingertip, the pause long enough to cross an edge on the way out without scrolling.
    private const float _dragScrollBand = 32;
    private const float _dragScrollSpeed = 900;
    private static readonly TimeSpan _dragScrollPause = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _dragScrollTick = TimeSpan.FromMilliseconds(16);
    private UITimer? _dragScrollTimer;
    // The route forgets its drag when it ends; the scrolling keeps the last hover until the drag leaves or drops.
    private DragInput _dragScrollHover;

    // Each hover of the drag decides again: inside a band the timer runs, anywhere else and at the end it stops.
    private void AimDragScroll(in DragInput input)
    {
        if (input.Kind is not (DragInputKind.Enter or DragInputKind.Over) || !PullsDragScroll(input.Position))
        {
            StopDragScroll();
            return;
        }
        _dragScrollHover = input;
        var timer = _dragScrollTimer ??= CreateDragScrollTimer();
        if (timer.IsRunning) { return; }
        timer.Interval = _dragScrollPause;
        timer.Start();
    }

    private UITimer CreateDragScrollTimer()
    {
        var timer = new UITimer(_surface.Root);
        timer.Tick += (_, _) =>
        {
            timer.Interval = _dragScrollTick;
            if (!StepDragScroll()) { StopDragScroll(); }
            return default;
        };
        return timer;
    }

    private void StopDragScroll()
    {
        _dragScrollTimer?.Stop();
        _dragScrollHover = default;
    }

    private bool PullsDragScroll(PointF position)
    {
        for (var current = HitTest(position); current is not null; current = current.Parent)
        {
            if (current.SupportsTouchPanMomentum && CanReceive(current) && DragScrollPull(current, position) != PointF.Empty)
            {
                return true;
            }
        }
        return false;
    }

    // The innermost area that can still move takes the step; one already at its end passes it to the area around it.
    // The content under a drag that stands still has changed, so the drag hovers again where it is.
    private bool StepDragScroll()
    {
        var drag = _dragScrollHover;
        if (_surface.Host is not { } host || drag.Session != _dragSession || drag.Session.Token == 0) { return false; }
        // Input already waiting is newer than this step and decides the next one.
        if (host.Input.Count != 0) { return true; }
        float step = _dragScrollSpeed * (float)_dragScrollTick.TotalSeconds;
        bool pulled = false;
        for (var current = HitTest(drag.Position); current is not null; current = current.Parent)
        {
            if (!current.SupportsTouchPanMomentum || !CanReceive(current)) { continue; }
            var pull = DragScrollPull(current, drag.Position);
            if (pull == PointF.Empty) { continue; }
            pulled = true;
            var amount = new PointF(pull.X * step, pull.Y * step);
            if (current.ConsumeTouchPan(amount) == amount) { continue; }
            host.Input.Enqueue(new WindowInput { Kind = WindowInputKind.Drag, Drag = drag with { Kind = DragInputKind.Over } });
            host.Application.Wake();
            return true;
        }
        // Edge case: every area under the drag is at its end. The timer keeps watching only while a band still holds
        // the drag, since content can grow or another area can scroll under it without the drag moving.
        return pulled;
    }

    // From -1 to 1 on each axis: how deep the point is inside the band at the near or far edge of the control.
    private static PointF DragScrollPull(Control control, PointF position)
    {
        var origin = control.WindowOrigin;
        var size = control.Size;
        return new(Pull(position.X - origin.X, size.Width), Pull(position.Y - origin.Y, size.Height));

        static float Pull(float at, float extent)
        {
            // Edge case: in a small area the two bands never meet, so its middle third scrolls nothing.
            float band = Math.Min(_dragScrollBand, extent / 3);
            if (!(band > 0) || at < 0 || at > extent) { return 0; }
            return at < band ? (at - band) / band : at > extent - band ? (at - (extent - band)) / band : 0;
        }
    }
}
