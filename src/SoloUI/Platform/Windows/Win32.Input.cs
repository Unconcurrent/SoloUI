using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseTrack
    {
        internal uint Size;
        internal uint Flags;
        internal nint Window;
        internal uint HoverTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IconInfo
    {
        internal int IsIcon;
        internal uint HotX;
        internal uint HotY;
        internal nint Mask;
        internal nint Color;
    }

    [LibraryImport("user32.dll")]
    internal static partial int TrackMouseEvent(ref MouseTrack track);

    [LibraryImport("user32.dll")]
    internal static partial short GetKeyState(int key);

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    internal static partial nint GetKeyboardLayout(uint thread);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    internal static partial uint MapVirtualKeyEx(uint key, uint map, nint layout);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    internal static partial int SystemParametersInfo(uint action, uint input, out uint value, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint GetSystemMenu(nint window, int revert);

    [LibraryImport("user32.dll")]
    internal static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    internal static partial int GetMessageTime();

    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")]
    internal static partial nint LoadCursor(nint instance, nint name);

    [LibraryImport("user32.dll")]
    internal static partial nint GetCursor();

    [LibraryImport("user32.dll")]
    internal static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll")]
    internal static partial nint CreateIconIndirect(in IconInfo info);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyCursor(nint cursor);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, void* pixels);
}
