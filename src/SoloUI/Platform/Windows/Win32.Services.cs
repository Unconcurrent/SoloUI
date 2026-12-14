using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class Win32
{
    [LibraryImport("user32.dll")]
    internal static partial int OpenClipboard(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int CloseClipboard();

    [LibraryImport("user32.dll")]
    internal static partial int EmptyClipboard();

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("user32.dll")]
    internal static partial int IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll")]
    internal static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll")]
    internal static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GlobalFree(nint memory);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    internal static partial int GlobalUnlock(nint memory);

    [LibraryImport("kernel32.dll")]
    internal static partial nuint GlobalSize(nint memory);

    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint ShellExecute(nint owner, string operation, string file, nint parameters, nint directory, int show);
}
