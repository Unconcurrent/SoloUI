using System.Runtime.InteropServices.JavaScript;

namespace SoloUI.Platform.Browser;

internal static partial class BrowserInterop
{
    [JSImport("attachInspector", _module)]
    internal static partial void AttachInspector(
        [JSMarshalAs<JSType.Function<JSType.String, JSType.Number>>] Action<string, int> handler);

    [JSImport("detachInspector", _module)]
    internal static partial void DetachInspector();

    [JSImport("replyInspector", _module)]
    internal static partial void ReplyInspector(int request, string result);

    [JSImport("inspectorBounds", _module)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial double[] InspectorBounds(int surface);
}
