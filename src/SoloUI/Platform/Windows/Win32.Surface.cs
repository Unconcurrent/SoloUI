using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class Win32
{
    internal const uint PopupStyle = 0x80000000;
    internal const uint PositionOnly = 0x0015;
    internal const uint SizeOnly = 0x0016;
    internal const uint NoActivateOrOrder = 0x0014;

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        internal uint Size;
        internal Rect Monitor;
        internal Rect Work;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MinMaxInfo
    {
        internal Point Reserved;
        internal Point MaxSize;
        internal Point MaxPosition;
        internal Point MinTrack;
        internal Point MaxTrack;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPos
    {
        internal const uint NoSize = 0x0001;
        internal const uint NoMove = 0x0002;
        internal nint Window, InsertAfter;
        internal int X, Y, Width, Height;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Paint
    {
        internal nint DeviceContext;
        internal int Erase;
        internal Rect Bounds;
        internal int Restore;
        internal int Incremental;
        internal fixed byte Reserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapInfo
    {
        internal uint Size;
        internal int Width;
        internal int Height;
        internal ushort Planes;
        internal ushort BitsPerPixel;
        internal uint Compression;
        internal uint ImageSize;
        internal int PixelsPerMeterX;
        internal int PixelsPerMeterY;
        internal uint ColorsUsed;
        internal uint ImportantColors;
    }

    internal static MonitorInfo GetMonitor(nint monitor)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        _ = GetMonitorInfo(monitor, ref info);
        return info;
    }

    [LibraryImport("user32.dll")]
    internal static partial int GetClientRect(nint window, out Rect rectangle);

    [LibraryImport("user32.dll")]
    internal static partial int GetWindowRect(nint window, out Rect rectangle);

    [LibraryImport("user32.dll")]
    internal static partial int ClientToScreen(nint window, ref Point point);

    [LibraryImport("user32.dll")]
    internal static partial int ScreenToClient(nint window, ref Point point);

    [LibraryImport("user32.dll")]
    internal static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDesktopWindow();

    [LibraryImport("user32.dll")]
    internal static partial nint ChildWindowFromPointEx(nint parent, Point point, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowEnabled(nint window);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint window, uint attribute, out uint value, uint size);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "IsChild")]
    internal static partial int IsChildWindow(nint parent, nint child);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int AdjustWindowRectExForDpi(ref Rect rectangle, uint style, int menu, uint extendedStyle, uint dpi);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint BeginDeferWindowPos(int count);

    [LibraryImport("user32.dll")]
    internal static partial nint DeferWindowPos(nint batch, nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int EndDeferWindowPos(nint batch);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    internal static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsZoomed(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int EnableWindow(nint window, int enabled);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SetWindowText(nint window, string text);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    internal static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromRect(in Rect rectangle, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    internal static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    internal static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCapture(nint window);

    [LibraryImport("user32.dll")]
    internal static partial nint GetCapture();

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseCapture();

    [LibraryImport("user32.dll")]
    internal static partial int InvalidateRect(nint window, Rect* rectangle, int erase);

    [LibraryImport("user32.dll")]
    internal static partial int UpdateWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial nint BeginPaint(nint window, out Paint paint);

    [LibraryImport("user32.dll")]
    internal static partial int EndPaint(nint window, in Paint paint);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateCompatibleDC(nint reference);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint colorUse, out nint pixels, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint dc, nint resource);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint resource);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    internal static partial int GdiFlush();

    [LibraryImport("gdi32.dll")]
    internal static partial int BitBlt(nint dc, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);

    [LibraryImport("gdi32.dll")]
    internal static partial int PatBlt(nint dc, int x, int y, int width, int height, uint operation);
}
