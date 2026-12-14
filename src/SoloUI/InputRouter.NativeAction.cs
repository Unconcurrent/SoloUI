using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private InputOrigin _nativeOrigin;
    private NativeActionRequest? _nativeAction;

    internal bool CanBeginNativeAction(Control recipient) => recipient.Surface == _surface && recipient.CanTakeInput &&
        recipient.Window?.IsModalBlocked != true && _surface.Host is { IsRetiring: false, IsRouteSuspended: false } &&
        _surface.Owner.ActiveDesignSurface is null && _phase == RoutePhase.Done && !_deliveringTouch &&
        Capture is null && _lastButtons == PointerButtons.None;

    internal ValueTask RouteNativeAction(InputOrigin origin, NativeActionRequest request)
    {
        if (origin == InputOrigin.None) { return default; }
        _routeHost = _surface.Host;
        StartedRoute = ++_routeId;
        _kind = WindowInputKind.NativeAction;
        _routeDesigner = null;
        _deliveredToDesigner = false;
        _nativeOrigin = origin;
        _nativeAction = request;
        _phase = RoutePhase.NativeAction;
        return Drive();
    }

    internal void ExpireNativeAction(InputOrigin origin)
    {
        if (_nativeOrigin == origin) { _nativeOrigin = InputOrigin.None; }
    }

    internal InvocationContext DescriptionInvocation(Control presenter) => ImplicitOrigin == InputOrigin.None ? default
        : CaptureInvocation(presenter, _kind == WindowInputKind.NativeAction ? InvocationKind.Accessibility : InvocationKind.Proxy);

    private ValueTask StepNativeAction()
    {
        var request = _nativeAction ?? throw new InvalidOperationException("The native action request has retired.");
        _nativeAction = null;
        try { return request.InvokeAsync(); }
        finally { if (_phase == RoutePhase.NativeAction) { _phase = RoutePhase.Done; } }
    }

    internal sealed class NativeActionRequest(Func<ValueTask<bool>> invoke)
    {
        internal bool Result { get; private set; }

        internal async ValueTask InvokeAsync() => Result = await invoke();
    }
}
