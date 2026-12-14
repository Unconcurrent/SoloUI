using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static partial class WindowsDpi
{
    internal static bool HasThreadContext => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393);

    internal static uint SystemDpi()
    {
        if (HasThreadContext)
        {
            return Math.Max(96, Win32.GetDpiForSystem());
        }

        var dc = GetDC(0);
        if (dc == 0)
        {
            return 96;
        }

        try
        {
            var dpi = GetDeviceCaps(dc, 88); // LOGPIXELSX
            return dpi > 0 ? (uint)dpi : 96;
        }
        finally
        {
            _ = ReleaseDC(0, dc);
        }
    }

    internal static uint WindowDpi(nint window)
    {
        if (HasThreadContext)
        {
            var dpi = Win32.GetDpiForWindow(window);
            return dpi == 0 ? SystemDpi() : dpi;
        }

        // Older systems use the host's process DPI awareness. Do not change it on the host's behalf.
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 3) &&
            GetDpiForMonitor(Win32.MonitorFromWindow(window, 2), 0, out var x, out _) >= 0 && x != 0)
        {
            return x;
        }

        return SystemDpi();
    }

    internal static void AdjustFrame(ref Win32.Rect bounds, uint style, uint dpi)
    {
        if (HasThreadContext)
        {
            _ = Win32.AdjustWindowRectExForDpi(ref bounds, style, 0, 0, dpi);
        }
        else
        {
            _ = AdjustWindowRectEx(ref bounds, style, 0, 0);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDeviceCaps(nint dc, int index);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, uint kind, out uint x, out uint y);

    [LibraryImport("user32.dll")]
    private static partial int AdjustWindowRectEx(ref Win32.Rect bounds, uint style, int menu, uint extendedStyle);
}
