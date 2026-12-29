using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using SoloUI.Platform.Linux;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Window : X11Surface, ILinuxWindow, IGraphicsWindow
{
    public GLSurface OpenGraphics()
    {
        var connection = Platform.Desktop.Connection;
        return new EglSurface(connection.Handle, connection.ScreenNumber, Window, Visual.Id, 0, null);
    }

    private readonly X11WindowResources _resources;
    private readonly X11Window? _owner;
    private readonly bool _resizable;
    private readonly bool _preferClientDecorations;
    private readonly bool _trackDesktopPlacement;
    private Point? _startupPosition;
    private bool _confirmedUndecorated;
    private SizeF _minimum;
    private SizeF _maximum;
    private WindowState _requestedState;
    private bool _stateRequested;
    private bool _shown;
    private bool _modal;
    private float _scale;
    private XcbCookie _stateReply;
    private bool _stateAgain;

    private X11Window(X11Platform platform, X11WindowResources resources, WindowOptions options,
        ISurfaceEvents events, X11Window? owner, float scale, Size pixels)
        : base(platform, resources.Window, resources.Graphics, resources.Visual, events)
    {
        _resources = resources;
        _owner = owner;
        _minimum = options.MinimumSize;
        _maximum = options.MaximumSize;
        _resizable = options.Resizable;
        _preferClientDecorations = options.PreferClientDecorations;
        _trackDesktopPlacement = options.TrackDesktopPlacement;
        _startupPosition = StartupPosition(options);
        _scale = scale;
        var suggested = platform.Desktop.SuggestedBounds(_startupPosition ?? Point.Empty, scale).Size;
        Configure(new(new(pixels.Width / scale, pixels.Height / scale), pixels, scale,
            WindowState.Normal, platform.Desktop.WindowManager.HasSystemChrome, suggested));
    }

    ILinuxDesktop ILinuxWindow.Desktop => Platform.Desktop;

    bool ILinuxWindow.IsDisposed => IsDisposed;

    internal override X11Surface? Owner => _owner;

    private X11Connection Connection => Platform.Desktop.Connection;

    private X11Atoms Atoms => Platform.Desktop.Atoms;

    internal static Result<IPlatformWindow, PlatformException> Create(X11Platform platform, WindowOptions options, ISurfaceEvents events)
    {
        var owner = options.Owner as X11Window;
        if (options.Owner is not null && (owner is null || owner.Platform != platform || owner.IsDisposed))
        {
            return new(new PlatformException("The X11 window owner is not live on this display."));
        }

        var saved = StartupPosition(options);
        var desktop = platform.Desktop;
        float scale = owner?.Configuration.Scale ?? (saved is { } position ? desktop.ScaleAt(position) : desktop.InitialScale);
        var size = X11Geometry.PixelSize(options.Size, options.MinimumSize, options.MaximumSize, scale);
        // A first launch has no saved placement. The requested size still includes the entire client surface.
        if (owner == null || options.StartupPlacement is not null)
        {
            var work = desktop.DisplayBounds(saved ?? Point.Empty);
            size = new(Math.Min(size.Width, work.Width), Math.Min(size.Height, work.Height));
        }
        if (options.Backdrop.OpacityPercent < 100) { desktop.Backdrop.RefreshForCreation(); }
        var alpha = desktop.Backdrop.Compositing && options.Backdrop.OpacityPercent < 100 ? desktop.Backdrop.Visual : null;
        var created = X11WindowResources.Create(desktop.Connection, size, popup: false, selectedVisual: alpha);
        if (!created.IsSuccess && alpha is not null)
        {
            created = X11WindowResources.Create(desktop.Connection, size, popup: false);
        }
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        bool transferred = false;
        try
        {
            var window = new X11Window(platform, created.Value, options, events, owner, scale, size);
            window.InitializeProperties(options.Title);
            if (options.DesktopFileId is { } id) window.SetDesktopClass(id);
            if (options.Icon is { } icon) { window.SetIcon(icon); }
            platform.Register(window);
            transferred = true;
            return new(window);
        }
        finally
        {
            if (!transferred)
            {
                created.Value.Dispose();
            }
        }
    }

    public void Show()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!_shown)
        {
            _shown = true;
            _ = XcbWindowNative.Map(Connection.Handle, Window);
        }

        RequestFrame();
    }

    public void Hide()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_shown)
        {
            _shown = false;
            Mapped = false;
            Platform.ForgetInput(this);
            _ = XcbWindowNative.Unmap(Connection.Handle, Window);
        }
    }

    private void SetDesktopClass(string id)
    {
        // ICCCM specifies two consecutive NUL-terminated strings for instance and class.
        byte[] data = Encoding.ASCII.GetBytes(id + '\0' + id + '\0');
        fixed (byte* pointer = data)
        {
            _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["WM_CLASS"], 31, 8, (uint)data.Length, pointer);
        }
    }

    public void SetTitle(string title)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(title);
        byte[] utf8 = Encoding.UTF8.GetBytes(title);
        fixed (byte* pointer = utf8)
        {
            _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["_NET_WM_NAME"],
                Atoms["UTF8_STRING"], 8, (uint)utf8.Length, pointer);
        }
    }

    public void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _minimum = minimum;
        _maximum = maximum;
        WriteSizeLimits();
    }

    public void SetIcon(Icon? icon)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        X11WindowIcon.Set(Connection, Window, Atoms["_NET_WM_ICON"], icon);
    }

    public void RequestSize(in SizeF size)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var pixels = X11Geometry.PixelSize(size, _minimum, _maximum, _scale);
        uint* dimensions = stackalloc uint[2] { (uint)pixels.Width, (uint)pixels.Height };
        _ = XcbWindowNative.Configure(Connection.Handle, Window, (1 << 2) | (1 << 3), dimensions);
    }

    public void RequestState(WindowState state)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }

        _requestedState = state;
        _stateRequested = true;
        if (Mapped)
        {
            SendStateRequest();
        }
        else if (_shown && state != WindowState.Minimized)
        {
            _ = XcbWindowNative.Map(Connection.Handle, Window);
        }
    }

    public void SetModalBlocked(bool blocked) => ObjectDisposedException.ThrowIf(IsDisposed, this);

    public void SetModal(bool modal)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _modal = modal;
        if (Mapped)
        {
            Platform.Desktop.WindowManager.Send(Window, "_NET_WM_STATE", modal ? 1u : 0,
                Atoms["_NET_WM_STATE_MODAL"], 0, 1);
        }
    }

    Result<ILinuxPortalParent, PlatformException> ILinuxWindow.ExportPortalParent()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return new(new X11PortalParent(Window));
    }

    private void InitializeProperties(string title)
    {
        SetTitle(title);
        uint* protocols = stackalloc uint[2] { Atoms["WM_DELETE_WINDOW"], Atoms["WM_TAKE_FOCUS"] };
        SetAtoms(Atoms["WM_PROTOCOLS"], new ReadOnlySpan<uint>(protocols, 2));
        uint type = Atoms["_NET_WM_WINDOW_TYPE_NORMAL"];
        SetAtoms(Atoms["_NET_WM_WINDOW_TYPE"], new ReadOnlySpan<uint>(&type, 1));
        uint process = (uint)Environment.ProcessId;
        _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["_NET_WM_PID"], 6, 32, 1, &process);
        uint* hints = stackalloc uint[9];
        new Span<uint>(hints, 9).Clear();
        hints[0] = 1;
        hints[1] = 1;
        _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["WM_HINTS"], Atoms["WM_HINTS"], 32, 9, hints);
        if (_owner is not null)
        {
            uint parent = _owner.Window;
            _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["WM_TRANSIENT_FOR"], 33, 32, 1, &parent);
        }
        if (_preferClientDecorations)
        {
            // Request no decorations on this managed toplevel. The WM's frame extents confirm its decision.
            uint motif = Atoms["_MOTIF_WM_HINTS"];
            uint* decoration = stackalloc uint[5] { 2, 0, 0, 0, 0 };
            _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, motif, motif, 32, 5, decoration);
        }

        WriteSizeLimits();
    }

    private void SetAtoms(uint property, ReadOnlySpan<uint> atoms)
    {
        fixed (uint* pointer = atoms)
        {
            _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, property, 4, 32, (uint)atoms.Length, pointer);
        }
    }

    private void WriteSizeLimits()
    {
        uint* hints = stackalloc uint[18];
        new Span<uint>(hints, 18).Clear();
        hints[0] = (1 << 4) | (1 << 5);
        hints[5] = (uint)X11Geometry.Minimum(_minimum.Width, _scale);
        hints[6] = (uint)X11Geometry.Minimum(_minimum.Height, _scale);
        hints[7] = (uint)Math.Max(hints[5], X11Geometry.Maximum(_maximum.Width, _scale));
        hints[8] = (uint)Math.Max(hints[6], X11Geometry.Maximum(_maximum.Height, _scale));
        if (!_resizable)
        {
            hints[5] = hints[7] = (uint)Configuration.PixelSize.Width;
            hints[6] = hints[8] = (uint)Configuration.PixelSize.Height;
        }

        _ = XcbWindowNative.SetProperty(Connection.Handle, 0, Window, Atoms["WM_NORMAL_HINTS"], Atoms["WM_SIZE_HINTS"], 32, 18, hints);
    }

    protected override void DisposeNative()
    {
        if (_stateReply.Sequence != 0)
        {
            XcbExtensions.DiscardReply(Connection.Handle, _stateReply.Sequence);
            _stateReply = default;
        }

        _resources.Dispose();
    }
}
