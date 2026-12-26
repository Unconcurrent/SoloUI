using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private void NotifyToolTip(bool failed)
    {
        var window = _surface.Owner;
        var resting = _kind == WindowInputKind.HoverRefresh ||
            _kind == WindowInputKind.Pointer && _pointer.Kind is PointerInputKind.Move or PointerInputKind.Enter;
        if (!failed && PresentWindowHint(window, resting)) { return; }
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

    private bool PresentWindowHint(Window window, bool resting)
    {
        if (_surface.Root != window || window.ActiveDesignSurface is not null ||
            !resting && _kind is not (WindowInputKind.Pointer or WindowInputKind.Wheel)) { return false; }

        bool down = _kind == WindowInputKind.Pointer && _pointer.Kind == PointerInputKind.Down;
        // A wheel changes what is under a stationary pointer. Keep its hover until the next hit test.
        bool hover = (resting || _kind == WindowInputKind.Wheel) && Capture is null;
        var hit = (down || hover) && _pointerInside && _hoverPath.Count > 0 ? _hoverPath[0] : null;
        if (!window.OnToolTipInput(hit, _lastPointer, down ? _pointer.Button : Input.PointerButton.None)) { return false; }
        window.HideToolTip();
        return true;
    }
}
