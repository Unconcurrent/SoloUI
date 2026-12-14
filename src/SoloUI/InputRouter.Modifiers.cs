using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    private byte _controlKeys;

    private void NotifyPointerModifiers(KeyInput input)
    {
        var modifiers = input.Modifiers;
        if (input.Key is Key.LeftControl or Key.RightControl)
        {
            byte side = input.Key == Key.LeftControl ? (byte)1 : (byte)2;
            _controlKeys = input.IsDown ? (byte)(_controlKeys | side) : (byte)(_controlKeys & ~side);
            // X11 and Wayland can report the modifier snapshot before this key transition.
            modifiers = (modifiers & ~KeyModifiers.Control) | (_controlKeys != 0 ? KeyModifiers.Control : 0);
        }
        else if ((modifiers & KeyModifiers.Control) == 0) { _controlKeys = 0; }

        SetPointerModifiers(modifiers);
    }

    internal void RetirePointerModifiers()
    {
        // Releases delivered to another window cannot update this router's key sides.
        _controlKeys = 0;
        SetPointerModifiers(KeyModifiers.None);
    }

    private void SetPointerModifiers(KeyModifiers modifiers)
    {
        if (modifiers == _lastModifiers) { return; }
        _lastModifiers = modifiers;
        if (!_pointerInside || _routeDesigner is not null) { return; }
        for (int index = 0; index < _hoverPath.Count; index++)
        {
            var hover = _hoverPath[index];
            if (CanReceive(hover)) { hover.PointerModifiersChanged(_lastPointer, modifiers); }
        }
    }
}
