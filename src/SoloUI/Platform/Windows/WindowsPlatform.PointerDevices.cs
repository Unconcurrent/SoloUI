using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsPlatform
{
    private const uint _mouse = 0x02; // IMDT_MOUSE
    private const uint _touchpad = 0x10; // IMDT_TOUCHPAD
    private const uint _hardware = 1; // IMO_HARDWARE
    private const uint _system = 4; // IMO_SYSTEM
    private delegate* unmanaged[Stdcall]<int, int> _touchpadRegistration;

    private void EnablePointerDeviceReporting()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        fixed (char* library = "user32.dll")
        {
            var module = Win32.GetModuleHandle(library);
            // RegisterTouchpadCapableThread is documented as a User32 ordinal export.
            var address = module != 0 ? Win32.GetProcAddress(module, 2688) : 0;
            var register = (delegate* unmanaged[Stdcall]<int, int>)address;
            if (register != null && register(1) != 0)
            {
                _touchpadRegistration = register;
            }
        }
    }

    private void RestorePointerDeviceReporting()
    {
        if (_touchpadRegistration != null)
        {
            _ = _touchpadRegistration(0);
            _touchpadRegistration = null;
        }
    }

    internal static bool IsNativeButtonMessage() =>
        Win32.GetCurrentInputMessageSource(out var source) != 0 && source.Origin != 0 && source.Device is _mouse or _touchpad;

    internal PointerDeviceKind CurrentPointerDevice()
    {
        if (Win32.GetCurrentInputMessageSource(out var source) == 0)
        {
            return PointerDeviceKind.Unknown;
        }

        return ClassifyPointerDevice(source, _touchpadRegistration != null);
    }

    internal static PointerDeviceKind ClassifyPointerDevice(Win32.InputMessageSource source, bool distinguishesTrackpad) =>
        source switch
        {
            // A system-promoted wheel message can still supply the explicit trackpad device type.
            { Origin: _hardware or _system, Device: _touchpad } => PointerDeviceKind.Trackpad,
            { Origin: _hardware, Device: _mouse } when distinguishesTrackpad => PointerDeviceKind.Mouse,
            _ => PointerDeviceKind.Unknown,
        };
}

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct InputMessageSource
    {
        internal uint Device;
        internal uint Origin;
    }

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetProcAddress(nint module, nuint ordinal);

    [LibraryImport("user32.dll")]
    internal static partial int GetCurrentInputMessageSource(out InputMessageSource source);
}
