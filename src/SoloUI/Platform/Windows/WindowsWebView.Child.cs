using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsWebView
{
    private static nint CreateClipWindow(nint parent) =>
        CreateWindowEx(0, "STATIC", null, 0x46000000, 0, 0, 1, 1, parent, 0, 0, 0);

    private static bool MoveChildTo(nint child, nint parent)
    {
        Marshal.SetLastSystemError(0);
        return SetParent(child, parent) != 0 || Marshal.GetLastPInvokeError() == 0;
    }

    private static void PositionChild(nint child, Rectangle clip) =>
        _ = SetWindowPos(child, 0, clip.X, clip.Y, clip.Width, clip.Height, 0x14);

    private static unsafe void ConfigureBounds(nint controller, Rectangle bounds, Rectangle clip)
    {
        var rect = new Rect(bounds.Left - clip.Left, bounds.Top - clip.Top, bounds.Right - clip.Left, bounds.Bottom - clip.Top);
        _ = ((delegate* unmanaged[Stdcall]<nint, Rect, int>)WindowsCom.Method(controller, 6))(controller, rect);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowEx(uint extended, string type, string? title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint data);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetParent(nint child, nint parent);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")]
    private static partial int ShowChild(nint window, int command);

    [LibraryImport("user32.dll", EntryPoint = "DestroyWindow")]
    private static partial int DestroyChild(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint window);
}
