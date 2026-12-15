using System.Drawing;
using System.Runtime.InteropServices.JavaScript;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    [JSExport]
    internal static void SetViewport(int id, int left, int top, int width, int height, float scale)
    {
        if (Current?.Find(id)?.Events is WindowHost { IsRetiring: false } host)
        {
            if (host.Surface is BrowserWindow window && scale > 0)
            {
                window.Workspace.Resize(new(left / scale, top / scale, width / scale, height / scale));
            }
            host.Root.SetViewport(new Rectangle(left, top, width, height));
        }
    }

    [JSImport("cultureReady", _module)]
    internal static partial void CultureReady(double elapsed);

    [JSImport("cultureName", _module)]
    internal static partial string CultureName(string tag, string language);

    [JSImport("numberSymbols", _module)]
    internal static partial string NumberSymbols();

    [JSImport("calendarNames", _module)]
    internal static partial string CalendarNames();

    [JSImport("shortTimestamp", _module)]
    internal static partial string ShortTimestamp(double milliseconds);

    [JSImport("shortDatePattern", _module)]
    internal static partial string ShortDatePattern(string locale);

    [JSImport("localDay", _module)]
    internal static partial int LocalDay();
}
