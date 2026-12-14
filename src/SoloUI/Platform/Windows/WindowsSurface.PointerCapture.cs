using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private PointerHandoff _handoff;
    private bool _managedPointerCapture;

    internal bool HasNativeGestureCapture =>
        Handle != 0 && Win32.GetCapture() == Handle && Win32.GetForegroundWindow() == NativeKeyboardWindow.Handle;

    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        _managedPointerCapture = captured;
        if (captured)
        {
            _handoff = default;
            // Native button ingress may already have reserved capture for this exact press.
            // Calling SetCapture again can synchronously report a capture change on the same HWND.
            if (Win32.GetCapture() != Handle)
            {
                _ = Win32.SetCapture(Handle);
            }

            return;
        }

        var button = Platform.HeldButton(this, continuingPress);
        if (button != PointerButton.None)
        {
            // Native capture must outlive managed capture until the exact deferred operation takes it.
            _handoff = new PointerHandoff(continuingPress, button, Claimed: false);
            Platform.Wake();
        }
        else
        {
            ReleaseNativePointerCapture();
        }
    }

    private InputOrigin RecordPointerButton(PointerButton button, bool released, PointerButtons buttons)
    {
        var origin = Platform.RecordOrigin(this);
        Platform.EndPress(button);
        if (released)
        {
            if (buttons == PointerButtons.None && !_managedPointerCapture && _handoff == default)
            {
                ReleaseNativePointerCapture();
            }
        }
        else
        {
            if (_handoff.Button == button)
            {
                _handoff = default;
            }

            if (WindowsPlatform.IsNativeButtonMessage() && Win32.GetForegroundWindow() == NativeKeyboardWindow.Handle &&
                WindowsPlatform.IsButtonHeld(button))
            {
                if (Win32.GetCapture() == 0)
                {
                    _ = Win32.SetCapture(Handle);
                }

                if (HasNativeGestureCapture)
                {
                    Platform.BeginCapturedPress(this, button, origin);
                }
            }
        }

        return origin;
    }

    internal PointerButton ClaimPointerHandoff(InputOrigin origin)
    {
        var button = Platform.HeldButton(this, origin);
        if (_handoff.Origin != origin || _handoff.Claimed || button == PointerButton.None)
        {
            return PointerButton.None;
        }

        _handoff = _handoff with { Claimed = true };
        return button;
    }

    internal bool IssuePointerHandoff(InputOrigin origin)
    {
        if (_handoff.Origin != origin || !_handoff.Claimed || Platform.HeldButton(this, origin) != _handoff.Button)
        {
            return false;
        }

        var window = Handle;
        var button = _handoff.Button;
        return Platform.ReleaseGestureCapture(ReleaseNativePointerCapture) && Handle == window && Visible &&
            Win32.IsWindowEnabled(window) != 0 && Win32.GetCapture() == 0 && !WindowsPlatform.HasQueuedButtonTransitions &&
            Win32.GetForegroundWindow() == NativeKeyboardWindow.Handle && WindowsPlatform.IsButtonHeld(button);
    }

    internal void CancelPointerHandoff(InputOrigin origin)
    {
        if (_handoff.Origin == origin)
        {
            ReleaseNativePointerCapture();
        }
    }

    internal void ReleaseUnclaimedPointerHandoff()
    {
        if (_handoff != default && !_handoff.Claimed)
        {
            ReleaseNativePointerCapture();
        }
    }

    internal void CancelNativePointerCapture()
    {
        var hadCapture = _managedPointerCapture;
        ReleaseNativePointerCapture();
        if (hadCapture)
        {
            Events.PointerCaptureLost();
        }
    }

    private void NativePointerCaptureChanged()
    {
        var hadCapture = _managedPointerCapture;
        _managedPointerCapture = false;
        _handoff = default;
        Platform.EndPresses(this);
        if (hadCapture)
        {
            Events.PointerCaptureLost();
        }
    }

    private void ReleaseNativePointerCapture()
    {
        _handoff = default;
        _managedPointerCapture = false;
        Platform.EndPresses(this);
        if (Handle == 0 || Win32.GetCapture() != Handle)
        {
            return;
        }

        _ = Win32.ReleaseCapture();
    }

    private readonly record struct PointerHandoff(InputOrigin Origin, PointerButton Button, bool Claimed);
}
