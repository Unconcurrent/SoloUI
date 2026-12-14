using System.Drawing;
using System.Runtime.InteropServices.JavaScript;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    [JSExport]
    internal static void SetViewport(int id, int left, int top, int width, int height)
    {
        if (Current?.Find(id)?.Events is WindowHost { IsRetiring: false } host)
        {
            host.Root.SetViewport(new Rectangle(left, top, width, height));
        }
    }

    [JSImport("localDay", _module)]
    internal static partial int LocalDay();
}
