using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static partial class WindowsDate
{
    internal static unsafe string? ShortPattern(string locale)
    {
        const uint shortDate = 0x1f; // LOCALE_SSHORTDATE
        const int capacity = 128;
        char* pattern = stackalloc char[capacity];
        int length = GetLocaleInfoEx(locale, shortDate, pattern, capacity);
        return length > 1 ? new string(pattern, 0, length - 1) : null;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetLocaleInfoEx(string locale, uint type, char* data, int capacity);
}
