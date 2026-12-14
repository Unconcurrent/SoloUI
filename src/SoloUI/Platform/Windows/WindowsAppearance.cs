using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SoloUI.Platform.Windows;

internal static partial class WindowsAppearance
{
    private const string _personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    internal static bool AllowsTransparency() => OperatingSystem.IsWindows() &&
        Registry.GetValue(_personalize, "EnableTransparency", 1) is not 0;

    internal static SystemAppearance Read()
    {
        var isDark = OperatingSystem.IsWindows() && Registry.GetValue(_personalize, "AppsUseLightTheme", 1) is 0;
        var accent = DwmGetColorizationColor(out var color, out _) >= 0
            ? Color.FromArgb((int)(color | 0xff000000)) : Color.Empty;
        return new SystemAppearance(isDark, accent);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetColorizationColor(out uint color, out int opaque);
}
