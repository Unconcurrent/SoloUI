using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private void NotifyToolTip(bool failed)
    {
        var window = _surface.Owner;
        var resting = _kind == WindowInputKind.HoverRefresh ||
            _kind == WindowInputKind.Pointer && _pointer.Kind is PointerInputKind.Move or PointerInputKind.Enter;
        if (resting && !failed && _pointerInside)
        {
            if (_surface.Root == window && window.ActiveDesignSurface is { } design)
            {
                if (design.LayoutToolTip?.Invoke(_lastPointer) is { } text) { window.ToolTipForDesignGrip(text, _lastPointer); }
                else { window.HideToolTip(); }
            }
            else if (!_deliveredToDesigner) { window.ToolTipPointer(_hoverPath.Count > 0 ? _hoverPath[0] : null, _lastPointer); }
            else { window.HideToolTip(); }
        }
        else if (_kind is WindowInputKind.Pointer or WindowInputKind.Key or WindowInputKind.Wheel)
        {
            window.HideToolTip();
        }
    }
}
