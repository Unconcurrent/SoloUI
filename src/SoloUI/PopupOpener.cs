using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI;

// A showing's user trigger is separate from its placement anchor. Only controls declare trigger geometry.
internal readonly struct PopupOpener(Control control, object? part = null, PointerButton button = PointerButton.Left,
    Func<RectangleF>? bounds = null)
{
    internal Control Control { get; } = control;
    private int Attachment { get; } = control.Attachment;
    private object? Part { get; } = part;
    internal PointerButton Button { get; } = button;
    private Func<RectangleF>? Bounds { get; } = bounds;

    internal bool IsSame(in PopupOpener other) => Control == other.Control && Attachment == other.Attachment &&
        Button == other.Button && Equals(Part, other.Part);

    internal bool AcceptsActivation(InvocationContext invocation) =>
        Control.Surface is { } surface && invocation.IsPopupActivationOn(surface);

    internal static Result<PlatformException> RefuseActivation() =>
        new(new PlatformException("The activation that requested this popup is no longer available."));

    internal bool TryToggle(InvocationContext invocation) =>
        Control.Window?.Popups.TryToggle(this, invocation) == true;

    internal bool KeepsOnPress(Control? hit, PointF point, PointerButton button)
    {
        if (Control is not { CanTakeInput: true } control || control.Attachment != Attachment || Button != button ||
            hit is null || hit.Surface != control.Surface)
        {
            return false;
        }

        // Titles share a live native grab while switching presentation, but still have individual toggle identities.
        if (button == PointerButton.Left && control.Parent is MenuBar bar &&
            hit is MenuItem { Submenu: not null, CanTakeInput: true } title && title.Parent == bar)
        {
            return true;
        }

        for (var current = hit; current is not null; current = current.Parent)
        {
            if (current != control) { continue; }
            var origin = control.WindowOrigin;
            return (Bounds?.Invoke() ?? control.LocalBounds).Contains(point.X - origin.X, point.Y - origin.Y);
        }
        return false;
    }
}

// InputRouter supplies a stable identity across down/up, and a new identity for independent input.
internal readonly record struct PopupGesture(InputRouter Router, int Route)
{
    internal static PopupGesture Capture(in DeliveryStamp delivery) =>
        new(delivery.Surface.Router, delivery.Surface.Router.PopupGestureRoute(delivery.Route));
}
