using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal sealed unsafe partial class WpeWebView
{
    private OptionRequest? _option;

    private sealed class OptionRequest(nint native, long attachment, RectangleF anchor)
    {
        internal nint Native => native;
        internal long Attachment => attachment;
        internal RectangleF Anchor => anchor;
        internal nuint ClosedHandler { get; set; }
        internal IWebViewOptionMenu? Showing { get; set; }
    }

    private void ConnectOptionMenu() =>
        Connect(_web, "show-option-menu", (nint)(delegate* unmanaged<nint, nint, Rectangle*, nint, int>)&ShowOptionMenu);

    [UnmanagedCallersOnly]
    private static int ShowOptionMenu(nint web, nint menu, Rectangle* rectangle, nint data)
    {
        var owner = Owner(data);
        try { return owner.OnOptionMenu(menu, *rectangle); }
        catch (Exception error) when (owner.HaveReported(error)) { return 0; }
    }

    private int OnOptionMenu(nint menu, Rectangle anchor)
    {
        FinishOption(null);
        if (_closed || !_focused || !site.AcceptsNativeInput(_placement.Attachment)) { return 0; }
        var request = new OptionRequest(WpeGObject.Ref(menu), _placement.Attachment, anchor);
        request.ClosedHandler = WpeGObject.Connect(menu, "close", (nint)(delegate* unmanaged<nint, nint, void>)&OptionClosed,
            GCHandle.ToIntPtr(_callbacks), 0, 0);
        _option = request;
        if (!site.Application.Posts.TryPost(new PostedWork(() => OpenOption(request)))) { FinishOption(null); }
        return 1;
    }

    private void OpenOption(OptionRequest request)
    {
        if (_option != request) { return; }
        uint count = WpeNative.OptionCount(request.Native);
        var choices = new WebViewOption[count];
        for (uint index = 0; index < count; ++index)
        {
            nint item = WpeNative.OptionItem(request.Native, index);
            choices[index] = new(WpeGObject.Text(WpeNative.OptionLabel(item)) ?? string.Empty,
                WpeNative.OptionEnabled(item) != 0, WpeNative.OptionSelected(item) != 0, WpeNative.OptionGroup(item) != 0);
        }
        request.Showing = site.ShowOptions(request.Attachment, request.Anchor, choices, FinishOption);
        if (request.Showing is null) { FinishOption(null); }
        else { RefreshInput(restart: true); }
    }

    private void FinishOption(int? selection) => RetireOption(selection, tellEngine: true);

    private void RetireOption(int? selection, bool tellEngine)
    {
        if (_option is not { } request) { return; }
        _option = null;
        WpeGObject.Disconnect(request.Native, request.ClosedHandler);
        try
        {
            if (tellEngine)
            {
                if (selection is { } chosen) { WpeNative.ActivateOption(request.Native, (uint)chosen); }
                WpeNative.CloseOption(request.Native);
            }
        }
        finally
        {
            WpeGObject.Unref(request.Native);
            request.Showing?.Dispose();
        }
        RefreshInput(restart: true);
    }

    [UnmanagedCallersOnly]
    private static void OptionClosed(nint menu, nint data)
    {
        var owner = Owner(data);
        try { owner.RetireOption(null, tellEngine: false); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }
}
