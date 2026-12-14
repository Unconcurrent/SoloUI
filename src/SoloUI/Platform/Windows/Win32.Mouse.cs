using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseHookData
    {
        internal Point Point;
        internal nint Window;
        internal uint HitTest;
        internal nuint Information;
        internal uint Extra;
    }

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static partial nint SetWindowsHookEx(
        int type, delegate* unmanaged[Stdcall]<int, nuint, nint, nint> procedure, nint instance, uint thread);

    [LibraryImport("user32.dll")]
    internal static partial int UnhookWindowsHookEx(nint hook);

    [LibraryImport("user32.dll")]
    internal static partial nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial uint GetQueueStatus(uint flags);
}
