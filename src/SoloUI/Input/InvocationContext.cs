using System.Drawing;
using SoloUI.Platform;

namespace SoloUI.Input;

/// <summary>How a control operation was invoked.</summary>
public enum InvocationKind
{
    /// <summary>Called from code without a routed input event.</summary>
    Programmatic,
    /// <summary>Invoked by a pointer event.</summary>
    PointerGesture,
    /// <summary>Invoked by a key event.</summary>
    Key,
    /// <summary>Invoked by a registered shortcut.</summary>
    Shortcut,
    /// <summary>Invoked by a presenter of another control's operation.</summary>
    Proxy,
    /// <summary>Invoked by a direct touch gesture.</summary>
    Touch,
    /// <summary>Invoked by a native accessibility provider with a scoped platform origin.</summary>
    Accessibility,
}

/// <summary>The presenter and input cause captured for an operation.</summary>
/// <remarks>Copy the value before awaiting. Its native authority can expire while the operation is pending.</remarks>
public readonly struct InvocationContext
{
    private readonly SurfaceRoot? _surface;
    private readonly InputOrigin _origin;
    private readonly int _route;
    private readonly int _attachment;

    internal InvocationContext(Control presenter, RectangleF anchor, InvocationKind kind, in DeliveryStamp delivery)
    {
        Presenter = presenter;
        Anchor = anchor;
        Kind = kind;
        _surface = delivery.Surface;
        _origin = delivery.Surface.Router.RoutedOrigin;
        _route = delivery.Route;
        _attachment = delivery.Attachment;
        PopupGesture = PopupGesture.Capture(delivery);
    }

    /// <summary>Gets the control that presented this input, when the operation was routed.</summary>
    public Control? Presenter { get; }

    /// <summary>Gets the captured anchor in the presenter's surface coordinates.</summary>
    public RectangleF Anchor { get; }

    /// <summary>Gets the source of the invocation.</summary>
    public InvocationKind Kind { get; }

    internal PopupGesture PopupGesture { get; }

    internal bool IsCurrentOn(SurfaceRoot surface) => surface == _surface &&
        Presenter is { CanTakeInput: true } presenter && presenter.Surface == surface &&
        presenter.Attachment == _attachment && surface.Router.CanDeliver(_route);

    internal bool IsPopupActivationOn(SurfaceRoot surface) =>
        Kind != InvocationKind.Programmatic && IsCurrentOn(surface) && surface.Router.IsRoutingPopupActivation;

    internal InputOrigin OriginFor(SurfaceRoot surface)
    {
        if (!IsCurrentOn(surface))
        {
            return InputOrigin.None;
        }

        return surface.Router.RoutedOrigin == _origin ? _origin : InputOrigin.None;
    }
}
