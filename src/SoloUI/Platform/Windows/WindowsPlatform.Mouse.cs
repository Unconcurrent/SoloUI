using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsPlatform
{
    private readonly WindowsPresses _presses = new();
    private nint _mouseHook;

    internal static bool HasQueuedButtonTransitions
    {
        get
        {
            const uint mouseButtons = 4; // QS_MOUSEBUTTON
            return (Win32.GetQueueStatus(mouseButtons) >> 16 & mouseButtons) != 0;
        }
    }

    private PlatformException? WatchMouseMessages()
    {
        // The thread hook observes button transitions also when a native dialog or menu consumes them itself.
        _mouseHook = Win32.SetWindowsHookEx(7, &MouseProcedure, 0, Win32.GetCurrentThreadId());
        return _mouseHook == 0 ? LastError("SetWindowsHookExW for thread mouse input") : null;
    }

    private void StopWatchingMouseMessages()
    {
        if (_mouseHook != 0)
        {
            _ = Win32.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint MouseProcedure(int code, nuint message, nint data)
    {
        if (code == 0 && _current is { } platform)
        {
            var id = (uint)message;
            uint extra = 0;
            if (data != 0 && id is (>= 0x020b and <= 0x020d or >= 0x00ab and <= 0x00ad))
            {
                extra = ((Win32.MouseHookData*)data)->Extra;
            }

            var button = WindowsPresses.Button(id, extra);
            if (button != PointerButton.None)
            {
                platform._presses.End(button);
            }
        }

        return Win32.CallNextHookEx(0, code, message, data);
    }

    internal void EndPresses(WindowsSurface surface) => _presses.EndWindow(surface.Handle);

    internal void RetireThreadPointerCapture()
    {
        _presses.EndAll();
        if (_surfaces.TryGetValue(Win32.GetCapture(), out var captured))
        {
            captured.CancelNativePointerCapture();
        }
    }

    private void ReleaseUnclaimedPointerHandoff()
    {
        if (_surfaces.TryGetValue(Win32.GetCapture(), out var captured))
        {
            captured.ReleaseUnclaimedPointerHandoff();
        }
    }

    internal void EndPress(PointerButton button) => _presses.End(button);

    internal void BeginCapturedPress(WindowsSurface surface, PointerButton button, InputOrigin origin) =>
        _presses.Begin(surface.Handle, button, origin);
}
