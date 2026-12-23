using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Platform.Linux;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed class WaylandWindowAdapter : WaylandSurfaceAdapter, ILinuxWindow, IGraphicsWindow
{
    public GLSurface OpenGraphics() => new EglSurface(_window.Connection.Display, 0, 0, 0, Surface.Handle,
        _window.PrepareGraphics, _window.InitialGraphicsSize);

    public WindowCapabilities Capabilities => new(
        InteractiveMove: true, InteractiveResize: true,
        SystemMenu: _window.CaptionActions.HasFlag(ClientCaptionActions.Menu), ProgrammaticPositioning: false)
    {
        Activation = Platform.Desktop.Activation.IsBound,
    };

    public ClientCaption? ClientCaption => new(Platform.CaptionStyle, _window.CaptionActions, RoundTopCorners: !_window.IsTiled);

    public WindowBackdropSupport BackdropSupport =>
        new(Transparency: true, Platform.Desktop.BackgroundBlur ? WindowBlurSupport.SystemPreset : WindowBlurSupport.Unavailable);

    public WindowBackdrop ApplyBackdrop(WindowBackdrop requested)
    {
        bool enabled = _window.ApplyBlur(Platform.Desktop.BackgroundEffects,
            Platform.Desktop.BackgroundBlur && requested.BlurPercent > 0);
        return requested with { BlurPercent = enabled ? 100 : 0 };
    }

    internal void BackdropChanged() => Events.BackdropChanged();

    private WaylandActivation? _activation;

    internal void RetireActivation(WaylandActivation activation)
    {
        if (!ReferenceEquals(_activation, activation)) { return; }
        _activation = null;
        Platform.UntrackActivation(activation);
    }

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin)
    {
        if (IsDisposed || !_window.IsMapped || _activation is not null || !Capabilities.Activation
            || source is not WaylandSurfaceAdapter input || input.Platform != Platform
            || Platform.FindOriginSeat(input, origin, WaylandInputAuthority.Activation, out uint serial) is not { } seat)
        {
            return new(new Result<PlatformException>(new PlatformException("Wayland has no live authority for activation.")));
        }

        var request = WaylandActivation.Create(this, input, seat, serial);
        if (!request.IsSuccess) { return new(new Result<PlatformException>(request.Error)); }
        var activation = request.Value;
        _activation = activation;
        Platform.TrackActivation(activation);
        return activation.Completion;
    }

    public unsafe Result<PlatformException> RequestDesktopActivation(string token)
    {
        byte[] encoded = Encoding.UTF8.GetBytes(token + '\0');
        fixed (byte* pointer = encoded) { return IssueActivationToken((nint)pointer); }
    }

    internal unsafe Result<PlatformException> IssueActivationToken(nint token)
    {
        if (IsDisposed || !_window.IsMapped || !Capabilities.Activation)
        {
            return new(new PlatformException("The target showing cannot be activated."));
        }
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = token;
        arguments[1].Pointer = Surface.Handle;
        Platform.Desktop.Activation.Send((uint)XdgActivationV1Request.Activate, arguments);
        return default;
    }

    ILinuxDesktop ILinuxWindow.Desktop => Platform.Desktop;

    bool ILinuxWindow.IsDisposed => IsDisposed;

    Result<ILinuxPortalParent, PlatformException> ILinuxWindow.ExportPortalParent()
    {
        var export = WaylandExportedParent.Create(this);
        return export.IsSuccess ? new(export.Value) : new(export.Error);
    }

    private readonly WaylandToplevel _window;

    private WaylandWindowAdapter(WaylandPlatform platform, WaylandSurfaceEvents events, WaylandToplevel window)
        : base(platform, events)
    {
        _window = window;
        Register();
    }

    internal override IWaylandPopupParent Native => _window;

    internal override WaylandProxy Surface => _window.Surface;

    internal override float Scale => _window.Scale;

    internal WaylandToplevel Window => _window;

    internal override bool HasLiveStorage => _window.HasLiveStorage;

    internal override PlatformException? Failure => _window.Failure;

    public override int BufferCount => _window.BufferCount;

    internal static Result<IPlatformWindow, PlatformException> Create(
        WaylandPlatform platform, WindowOptions options, WaylandSurfaceEvents events)
    {
        WaylandWindowAdapter? owner = options.Owner as WaylandWindowAdapter;
        if (options.Owner is not null && (owner is null || owner.Platform != platform || owner.IsDisposed))
        {
            return new(new PlatformException("The native window owner is not a live window on this Wayland connection."));
        }

        var created = WaylandToplevel.Create(platform.Desktop.Globals, options, events, owner?.Window);
        return created.IsSuccess ? new(new WaylandWindowAdapter(platform, events, created.Value)) : new(created.Error);
    }

    public void Show() => _window.Show();

    public void SetDesktopSession(DesktopWindowSession? session) => _window.SetDesktopSession(session);

    public void RequestStartupState(WindowState state) => _window.RequestStartupState(state);

    public void Hide()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _activation?.Dispose();
        Platform.ForgetInput(this);
        _window.Hide();
    }

    public void SetTitle(string title) => _window.SetTitle(title);

    public void SetIcon(Icon? icon) => _window.SetIcon(icon);

    public void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _window.SetSizeLimits(minimum, maximum);
    }

    public void RequestSize(in SizeF size)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _window.RequestSize(size);
    }

    public void RequestState(WindowState state)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _window.RequestState(state);
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin)
    {
        if (!_window.IsMapped || Platform.FindOriginSeat(this, origin, WaylandInputAuthority.MoveResize, out uint serial) is not { } seat)
        {
            return new(new PlatformException("Wayland has no live move authority for this window."));
        }

        _window.BeginMove(seat.Proxy.Handle, serial);
        return new(default(ValueTask<Result<PlatformException>>));
    }

    public bool SupportsTouchWindowInteraction => true;

    public IWindowTouchInteraction? BeginTouchWindowInteraction(in TouchInput down, Edges edges)
    {
        _ = edges == Edges.None ? BeginInteractiveMove(down.Origin) : BeginInteractiveResize(edges, down.Origin);
        return null;
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin)
    {
        uint nativeEdge = edges switch
        {
            Edges.Top => 1,
            Edges.Bottom => 2,
            Edges.Left => 4,
            Edges.Top | Edges.Left => 5,
            Edges.Bottom | Edges.Left => 6,
            Edges.Right => 8,
            Edges.Top | Edges.Right => 9,
            Edges.Bottom | Edges.Right => 10,
            _ => throw new ArgumentOutOfRangeException(nameof(edges)),
        };
        if (!_window.IsMapped || Platform.FindOriginSeat(this, origin, WaylandInputAuthority.MoveResize, out uint serial) is not { } seat)
        {
            return new(new PlatformException("Wayland has no live resize authority for this window."));
        }

        _window.BeginResize(seat.Proxy.Handle, serial, nativeEdge);
        return new(default(ValueTask<Result<PlatformException>>));
    }

    public Result<PlatformException> ShowSystemMenu(PointF position, InputOrigin origin)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }

        if (!Capabilities.SystemMenu || !_window.IsMapped ||
            Platform.FindOriginSeat(this, origin, WaylandInputAuthority.SystemMenu, out uint serial) is not { } seat)
        {
            return new(new PlatformException("The native window menu requires a live window and its routed input authority."));
        }

        _window.ShowWindowMenu(seat.Proxy.Handle, serial, position);
        return default;
    }

    public void SetModalBlocked(bool blocked)
    {
        // Wayland has no portable disable-window request. Core blocks owner
        // routing and owns the block's lifetime on every completion path.
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    public void SetModal(bool modal)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _window.SetModal(modal);
    }

    public override void RequestFrame() => _window.RequestFrame();

    public override bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels) =>
        _window.TryPresent(presentation, pixels);

    internal override void EmitPending() => _window.EmitPending();

    internal override void OutputsChanged() => _window.OutputsChanged();

    internal override void ReleaseAfterDisconnect() => _window.ReleaseAfterDisconnect();

    protected override void DisposeNative()
    {
        _activation?.Dispose();
        _window.Dispose();
    }
}
