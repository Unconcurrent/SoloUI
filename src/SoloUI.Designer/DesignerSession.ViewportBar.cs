using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ViewportBarPress? _viewportBarPress;

    private bool HandleViewportBarPointer(PointerEventArgs pointer, DesignSurface surface)
    {
        if (_viewportBarPress is { } active)
        {
            if (active.Gesture.Matches(pointer))
            {
                if (pointer.Button == PointerButton.Left && (pointer.Buttons & PointerButtons.Left) == 0)
                {
                    StopHeldViewportBar();
                }
                else if (pointer.Button == PointerButton.None && (pointer.Buttons & PointerButtons.Left) != 0)
                {
                    active.Bar.MoveDesignViewportTracking(pointer);
                }
                return true;
            }
            StopHeldViewportBar();
        }

        if (_layout is not null || _revealPress is not null ||
            pointer is not { Button: PointerButton.Left, Buttons: PointerButtons.Left, Modifiers: KeyModifiers.None } ||
            HitsLayoutHandle(pointer.WindowPosition) ||
            surface.HitTest(pointer.WindowPosition) is not ScrollBar { IsOwnedDesignerViewportBar: true } bar ||
            surface.TrackPointerGesture(pointer) is not { } gesture)
        {
            return false;
        }
        if (_toolboxPress is not null || surface.HasLiveToolboxDrag) { return true; }
        ClearRevealNavigation();
        _viewportBarPress = new(bar, gesture);
        bar.BeginDesignViewportTracking(gesture, pointer);
        return true;
    }

    private bool CancelHeldViewportBar(KeyEventArgs args, bool intercepted = false)
    {
        if (args is not { Key: Key.Escape, Modifiers: KeyModifiers.None, IsDown: true, IsRepeat: false } ||
            (args.Handled && !intercepted) || _viewportBarPress is not { Gesture.IsActive: true, Bar.TracksDesignViewport: true } press)
        {
            return false;
        }
        args.Handled = true;
        press.Bar.StopDesignViewportTracking();
        return true;
    }

    private void StopHeldViewportBar()
    {
        var press = _viewportBarPress;
        _viewportBarPress = null;
        press?.Bar.StopDesignViewportTracking();
    }

    private sealed record ViewportBarPress(ScrollBar Bar, DesignPointerGesture Gesture);
}
