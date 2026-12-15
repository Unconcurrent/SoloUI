using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed class BrowserWindow(
    BrowserPlatform platform, int id, BrowserWindow? owner, WindowOptions options, ISurfaceEvents events)
    : BrowserSurface(platform, id, owner, events), IPlatformWindow, IHostedWindowPeer
{
    private WindowState _state;
    private byte[]? _shelfIcon;
    internal BrowserWindow Desktop => (Owner as BrowserWindow)?.Desktop ?? this;
    internal HostedWindows Workspace { get; } = new();
    internal HostedWindow? Placement { get; private set; }
    public WindowCapabilities Capabilities => Placement is null ? default : new(true, true, true, false);
    public bool SupportsTouchWindowInteraction => Placement is not null;
    public IWindowTouchInteraction? BeginTouchWindowInteraction(in TouchInput down, Edges edges) =>
        Placement?.Touch(down.Position, edges);

    public void Show()
    {
        if (Owner is not null && Events is WindowHost host)
        {
            Placement = new(host, options, Desktop.Workspace, this);
        }
        BrowserInterop.Show(Id, options.Title, options.Size.Width, options.Size.Height);
        if (Placement is not null)
        {
            Placement.Show();
            SelectWindow();
        }
    }

    public void Place(HostedWindow item, int shelfIndex)
    {
        var rect = item.Bounds;
        var area = item.Group.Viewport;
        if (shelfIndex >= 0 && _shelfIcon is null && item.Window.Icon is { } icon)
        {
            using var image = icon.Render(20);
            _shelfIcon = image.Pixels.ToArray();
        }
        BrowserInterop.PlaceWindow(Id, rect.X, rect.Y, rect.Width, rect.Height, item.Visible, shelfIndex,
            area.X, area.Bottom, area.Width, shelfIndex >= 0 ? _shelfIcon : null);
        if (_state != item.State || ClientSize != rect.Size || Scale != Desktop.Scale)
        {
            _state = item.State;
            Configure(rect.Size, Desktop.Scale);
        }
    }

    public void Stack(int index) => BrowserInterop.StackWindow(Id, index);
    public void SelectWindow()
    {
        if (Placement is not { Visible: true, Blocked: false }) { return; }
        Platform.Activate(this, true);
        BrowserInterop.Focus(Id);
    }

    public void Hide() => BrowserInterop.Visible(Id, false);
    public void SetTitle(string title) => BrowserInterop.Title(Id, title);
    public void SetIcon(Drawing.Icon? icon)
    {
        _shelfIcon = null;
        if (Placement is { OnShelf: true } item) { item.Group.Arrange(); }
    }
    public void SetSizeLimits(in SizeF minimum, in SizeF maximum) => Placement?.Limits(minimum, maximum);
    public void RequestSize(in SizeF size) => Placement?.RequestSize(size);
    public void RequestState(WindowState state) => Placement?.RequestState(state);
    public void SetModalBlocked(bool blocked) => BrowserInterop.Block(Id, blocked);
    public void SetModal(bool modal)
    {
        IsModal = modal;
        BrowserInterop.Modal(Id, modal);
        Descriptions?.Refresh();
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        Placement?.Begin(Edges.None) ?? new(new PlatformException("The root belongs to its host."));

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin) =>
        Placement?.Begin(edges) ?? new(new PlatformException("The root belongs to its host."));

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin) =>
        BrowserInterop.Focus(Id) ? default : new(new Result<PlatformException>(new PlatformException("Browser focus was refused.")));
}
