using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed class BrowserWindow(
    BrowserPlatform platform, int id, BrowserWindow? owner, WindowOptions options, ISurfaceEvents events)
    : BrowserSurface(platform, id, owner, events), IPlatformWindow
{
    public void Show()
    {
        BrowserInterop.Show(Id, options.Title, options.Size.Width, options.Size.Height);
        if (Owner is not null) { Platform.Activate(this, true); }
    }

    public void Hide() => BrowserInterop.Visible(Id, false);
    public void SetTitle(string title) => BrowserInterop.Title(Id, title);
    public void SetSizeLimits(in SizeF minimum, in SizeF maximum) { }
    public void RequestSize(in SizeF size)
    {
        if (Owner is not null) { BrowserInterop.ResizeOwned(Id, size.Width, size.Height); }
    }
    public void RequestState(WindowState state) { }
    public void SetModalBlocked(bool blocked) => BrowserInterop.Block(Id, blocked);
    public void SetModal(bool modal)
    {
        IsModal = modal;
        BrowserInterop.Modal(Id, modal);
        Descriptions?.Refresh();
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        new(new PlatformException("Browser windows are positioned by their DOM host."));

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin) =>
        new(new PlatformException("Resize the browser window's DOM host."));

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin) =>
        BrowserInterop.Focus(Id) ? default : new(new Result<PlatformException>(new PlatformException("Browser focus was refused.")));
}
