using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private int _leftPopupPress;
    private int _rightPopupPress;
    private int _popupPressRoute;

    internal bool IsRoutingPopupActivation => _phase != RoutePhase.Done || _deliveringTouch;

    internal int PopupGestureRoute(int route) =>
        _kind == WindowInputKind.Pointer && _popupPressRoute != 0 ? _popupPressRoute : route;

    private void TrackPopupPress(PointerInput input)
    {
        _popupPressRoute = 0;
        if (input.Kind is not (PointerInputKind.Down or PointerInputKind.Up) ||
            input.Button is not (PointerButton.Left or PointerButton.Right))
        {
            return;
        }

        ref int buttonPress = ref (input.Button == PointerButton.Left ? ref _leftPopupPress : ref _rightPopupPress);
        if (input.Kind == PointerInputKind.Down) { buttonPress = _routeId; }
        _popupPressRoute = buttonPress;
        if (input.Kind == PointerInputKind.Up) { buttonPress = 0; }
    }

    private void DismissPopupsForPress(Control? hit, PointF position, PointerButton button)
    {
        var popups = _surface.Owner.Popups;
        popups.CloseOutsideAnchorCapturing(PopupCloseReason.OutsideClick, hit).ThrowIfAny();
        if (_surface.Root is Popup popup) { popup.CloseChildrenOutsidePress(hit, position, button); }
        else { popups.CloseGrabbingCapturing(PopupCloseReason.OutsideClick, hit: hit, point: position, button: button).ThrowIfAny(); }
    }
}
