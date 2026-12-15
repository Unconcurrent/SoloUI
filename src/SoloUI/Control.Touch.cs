using System.Drawing;
using SoloUI.Input;

namespace SoloUI;

/// <content>Direct touch gesture participation.</content>
public abstract partial class Control
{
    /// <summary>Gets the direct touch gestures this control can own.</summary>
    protected virtual TouchGestures SupportedTouchGestures => TouchGestures.None;

    /// <summary>Receives one direct touch gesture phase while the control owns that gesture.</summary>
    /// <param name="gesture">A snapshot of the latest gesture geometry and identities.</param>
    protected virtual void OnTouchGesture(in TouchGesture gesture) { }

    internal virtual TouchGestures DirectTouchGestures =>
        SupportedTouchGestures | (HasActivation ? TouchGestures.Tap : TouchGestures.None) |
        (ContextMenuEntry is not null ? TouchGestures.Hold : TouchGestures.None);

    internal virtual TouchGestures TouchGesturesAt(PointF local) => DirectTouchGestures;

    /// <summary>Whether a finger held still on this control lifts it for a drag, as a mouse press would begin one.</summary>
    internal bool HasDragBehavior => _composition?.InputAt(InputBehaviorPhase.Gesture) is DragBehavior;
    internal virtual bool UsesDefaultTouchActivation => true;

    internal virtual bool SupportsTouchPanMomentum => false;

    internal virtual PointF ConsumeTouchPan(PointF amount) => amount;

    internal void DeliverTouchGesture(in TouchGesture gesture)
    {
        int attachment = Attachment;
        var surface = Surface;
        OnTouchGesture(in gesture);
        if (Attachment != attachment || Surface != surface) { return; }
        if (gesture is { Kind: TouchGestures.Hold, Phase: TouchGesturePhase.Started } &&
            (SupportedTouchGestures & TouchGestures.Hold) == 0 && ContextMenuEntry is { } menu && Surface?.Host is { } host &&
            CanTakeInput)
        {
            var local = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
            var call = host.Root.Router.CaptureInvocation(this, InvocationKind.Touch, new RectangleF(gesture.Position, SizeF.Empty));
            host.Root.Router.ShowTouchContextMenu(menu, this, local, call);
        }
        if (UsesDefaultTouchActivation && gesture.Kind == TouchGestures.Tap && _activation is { } press)
        {
            PointF start = new(gesture.Start.X - WindowOrigin.X, gesture.Start.Y - WindowOrigin.Y);
            PointF position = new(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
            var phase = gesture.Phase;
            if (phase != TouchGesturePhase.Cancelled && press.PointerRegion is { } region && (!region(start) || !region(position)))
            {
                phase = TouchGesturePhase.Cancelled;
            }
            if (!press.TrackTouch(gesture.ContactId, phase) || Surface?.Router is not { } router || !CanTakeInput) { return; }
            if (PointerFocusable) { _ = Focus(); }
            if (Surface == surface && Attachment == attachment)
            {
                press.ActivateFromRoute(router.CaptureInvocation(this, InvocationKind.Touch));
            }
        }
    }

    internal void RunTouchCommand(in TouchGesture gesture, Func<InvocationContext, ValueTask> command)
    {
        if (gesture is { Kind: TouchGestures.Tap, Phase: TouchGesturePhase.Completed } && Surface?.Host is { } host)
        {
            host.Application.Boundary.Observe(command(host.Root.Router.CaptureInvocation(this, InvocationKind.Touch)));
        }
    }
}
