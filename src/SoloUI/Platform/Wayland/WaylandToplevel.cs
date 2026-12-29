using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform.Wayland;

// Owns the xdg role, confirmed configuration and presentation. Input and service
// routing are supplied by the platform adapter, not a second control tree.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandToplevel : IWaylandEvents, IWaylandPresentationHost, IWaylandScaleEvents,
    IWaylandPopupParent, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly ISurfaceEvents _events;
    private readonly WaylandProxy _surface;
    private readonly WaylandProxy _xdgSurface;
    private readonly WaylandProxy _toplevel;
    private readonly WaylandProxy _decoration;
    private readonly WaylandProxy _dialog;
    private bool _modal;
    private readonly WaylandSurfaceScale _scaling;
    private readonly WaylandPresentation _presentation;
    private readonly bool _resizable;
    private readonly WaylandToplevel? _owner;
    private readonly string? _desktopFileId;
    private string _title;
    private Icon? _icon;
    private bool _nativeIconSet;
    private WindowState _requestedState;
    private SizeF _requestedSize;
    private SizeF _minimum;
    private SizeF _maximum;
    private Size _logicalSize;
    private SizeF _suggestedBounds;
    private int _pendingWidth;
    private int _pendingHeight;
    private WindowState _state;
    private WindowState _pendingState;
    private bool _pendingActive;
    private bool _pendingTiled;
    private bool _active;
    private const uint _clientDecoration = 1;
    private const uint _serverDecoration = 2;
    private readonly uint _requestedDecoration;
    private bool _systemTitleBar;
    private bool _pendingSystemTitleBar;
    private bool _configured;
    private bool _shown;
    private bool _configurationPending;
    private bool _disposed;

    private WaylandToplevel(in WaylandWindowGlobals globals, WindowOptions options, ISurfaceEvents events, WaylandToplevel? owner)
    {
        _globals = globals;
        _events = events;
        _requestedSize = options.Size;
        _minimum = options.MinimumSize;
        _maximum = options.MaximumSize;
        _resizable = options.Resizable;
        _requestedDecoration = options.PreferClientDecorations ? _clientDecoration : _serverDecoration;
        _owner = owner;
        _title = options.Title;
        _desktopFileId = options.DesktopFileId;
        _icon = options.Icon;
        _surface = new(globals.Connection, this);
        _xdgSurface = new(globals.Connection, this);
        _toplevel = new(globals.Connection, this);
        _decoration = new(globals.Connection, this);
        _dialog = new(globals.Connection, this);
        _scaling = new(globals, _surface, this);
        _presentation = new(this);
        _desktopSession = options.DesktopSession;
    }

    public WaylandConnection Connection => _globals.Connection;

    public WaylandProxy SharedMemory => _globals.SharedMemory;

    public WaylandProxy Surface => _surface;

    public WaylandProxy DesktopSurface => _xdgSurface;

    public Size LogicalSize => _logicalSize;

    internal Size InitialGraphicsSize => WaylandWindowSizing.Pixels(_configured ? _logicalSize : RequestedSize(), Scale);

    public uint ConfigureSerial { get; private set; }

    public bool IsMapped => !_disposed && _shown && _presentation.IsMapped;

    public bool CanGrabChildPopup => IsMapped;

    public float Scale => _scaling.Scale;

    internal int BufferCount => _presentation.BufferCount;

    internal bool HasLiveStorage => _presentation.HasLiveStorage;

    internal SurfaceConfiguration Configuration => new(_logicalSize, WaylandWindowSizing.Pixels(_logicalSize, Scale),
        Scale, _state, _systemTitleBar, _suggestedBounds)
    {
        StartupSessionRestored = _startupSessionRestored,
    };

    internal PlatformException? Failure { get; private set; }

    internal static Result<WaylandToplevel, PlatformException> Create(
        in WaylandWindowGlobals globals, WindowOptions options, ISurfaceEvents events, WaylandToplevel? owner = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(events);
        WaylandWindowSizing.ValidateRequested(options.Size);
        WaylandWindowSizing.ValidateLimits(options.MinimumSize, options.MaximumSize);
        ArgumentNullException.ThrowIfNull(options.Title);
        var window = new WaylandToplevel(globals, options, events, owner);
        bool transferred = false;
        try
        {
            var initialized = window.Initialize();
            if (!initialized.IsSuccess)
            {
                return new(initialized.Error);
            }

            transferred = true;
            return new(window);
        }
        finally
        {
            if (!transferred)
            {
                window.Dispose();
            }
        }
    }

    internal void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_shown)
        {
            _shown = true;
            _configured = false;
            _pendingWidth = 0;
            _pendingHeight = 0;
            _pendingState = WindowState.Normal;
            _pendingActive = false;
            _pendingTiled = false;
            // xdg_toplevel discards these attributes on unmap. Reapply them
            // before the bufferless commit that begins each mapping sequence.
            SetTitle(_title);
            if (_desktopFileId != null) SendString(XdgToplevelRequest.SetAppId, _desktopFileId);
            if (_icon is not null || _nativeIconSet) { SendIcon(); }
            SetSizeLimits(_minimum, _maximum);
            if (_owner is { _disposed: false, _shown: true })
            {
                WaylandArgument parent = default;
                parent.Pointer = _owner._toplevel.Handle;
                _toplevel.Send((uint)XdgToplevelRequest.SetParent, new ReadOnlySpan<WaylandArgument>(&parent, 1));
            }

            SetModal(_modal);
            BeginDesktopSession();
            if (_initialCommitSent || _windowSession?.RestoreRequested != true) { RequestState(_requestedState); }
            _surface.Send((uint)WlSurfaceRequest.Commit, []);
            _initialCommitSent = true;
        }
    }

    internal void Hide()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_shown)
        {
            _shown = false;
            _configured = false;
            _presentation.Unmapped();
            _blurSize = default;
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[3];
            arguments.Clear();
            _surface.Send((uint)WlSurfaceRequest.Attach, arguments);
            _surface.Send((uint)WlSurfaceRequest.Commit, []);
        }
    }

    internal void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _title = title;
        SendString(XdgToplevelRequest.SetTitle, title);
    }

    private void SendString(XdgToplevelRequest request, string value)
    {
        byte[] text = Encoding.UTF8.GetBytes(value + '\0');
        fixed (byte* pointer = text)
        {
            WaylandArgument argument = default;
            argument.Pointer = (nint)pointer;
            _toplevel.Send((uint)request, new ReadOnlySpan<WaylandArgument>(&argument, 1));
        }
    }

    internal void SetIcon(Icon? icon)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _icon = icon;
        if (_shown && SendIcon() && _configured)
        {
            // Icon state is double-buffered. Commit it without touching the attached image.
            _surface.Send((uint)WlSurfaceRequest.Commit, []);
        }
    }

    private bool SendIcon()
    {
        if (_globals.Icons is not { } icons || !icons.Set(_toplevel, _globals.SharedMemory, _icon)) { return false; }
        _nativeIconSet = _icon is not null;
        return true;
    }

    internal void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        WaylandWindowSizing.ValidateLimits(minimum, maximum);
        _minimum = minimum;
        _maximum = maximum;
        Size size = RequestedSize();
        var limits = WaylandWindowSizing.Limits(minimum, maximum);
        SendSize(XdgToplevelRequest.SetMinSize, _resizable ? limits.Minimum : size);
        SendSize(XdgToplevelRequest.SetMaxSize, _resizable ? limits.Maximum : size);
    }

    internal void RequestSize(in SizeF size)
    {
        WaylandWindowSizing.ValidateRequested(size);
        _requestedSize = size;
        if (!_resizable)
        {
            SetSizeLimits(_minimum, _maximum);
        }

        if (_configured && _state == WindowState.Normal)
        {
            _logicalSize = RequestedSize();
            _configurationPending = true;
        }
    }

    internal void RequestState(WindowState state)
    {
        _startupStateFallback = null;
        switch (state)
        {
            case WindowState.Normal:
                _toplevel.Send((uint)XdgToplevelRequest.UnsetFullscreen, []);
                _toplevel.Send((uint)XdgToplevelRequest.UnsetMaximized, []);
                break;
            case WindowState.Maximized:
                _toplevel.Send((uint)XdgToplevelRequest.UnsetFullscreen, []);
                _toplevel.Send((uint)XdgToplevelRequest.SetMaximized, []);
                break;
            case WindowState.FullScreen:
                WaylandArgument output = default;
                _toplevel.Send((uint)XdgToplevelRequest.SetFullscreen, new ReadOnlySpan<WaylandArgument>(&output, 1));
                break;
            case WindowState.Minimized:
                // xdg-shell has no confirmation. Keep the last confirmed state.
                _toplevel.Send((uint)XdgToplevelRequest.SetMinimized, []);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state));
        }

        _requestedState = state;
    }

    internal void BeginMove(nint seat, uint serial) => SendInteractive(XdgToplevelRequest.Move, seat, serial, 0);

    internal void BeginResize(nint seat, uint serial, uint edge)
    {
        if (_resizable)
        {
            SendInteractive(XdgToplevelRequest.Resize, seat, serial, edge);
        }
    }

    internal void RequestFrame() => _presentation.RequestFrame();

    internal void OutputsChanged() => _scaling.OutputsChanged();

    internal bool TryPresent(PresentationTracker tracker, ReadOnlySpan<byte> pixels) => _presentation.TryPresent(tracker, pixels);

    internal void EmitPending()
    {
        if (!_disposed)
        {
            if (_configurationPending)
            {
                _configurationPending = false;
                PublishConfiguration();
            }

            _presentation.EmitReady();
        }
    }

    internal void PrepareGraphics(bool sync) => _presentation.PrepareGraphics(sync);

    public void PrepareCommit()
    {
        _scaling.ApplyGeometry(_logicalSize);
        if (_blurEnabled) { UpdateBlurRegion(); }
        Span<WaylandArgument> geometry = stackalloc WaylandArgument[4];
        geometry[0].Signed = 0;
        geometry[1].Signed = 0;
        geometry[2].Signed = _logicalSize.Width;
        geometry[3].Signed = _logicalSize.Height;
        _xdgSurface.Send((uint)XdgSurfaceRequest.SetWindowGeometry, geometry);
    }

    public void FrameReady()
    {
        if (!_disposed && _shown)
        {
            _events.FrameReady();
        }
    }

    public void PresentationAvailable()
    {
        if (!_disposed)
        {
            _events.PresentationAvailable();
        }
    }

    public void PresentationFailed(PlatformException failure) => Failure ??= failure;

    public void StorageReleased()
    {
        // The adapter retires disposed windows until this flag becomes false.
    }

    public void ScaleChanged()
    {
        if (_configured && _shown)
        {
            PublishConfiguration();
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _surface))
        {
            _scaling.SurfaceEvent(opcode, arguments);
        }
        else if (ReferenceEquals(proxy, _toplevel))
        {
            ToplevelEvent(opcode, arguments);
        }
        else if (ReferenceEquals(proxy, _decoration))
        {
            _pendingSystemTitleBar = arguments[0].Unsigned == _serverDecoration;
        }
        else if (ReferenceEquals(proxy, _xdgSurface) && opcode == (uint)XdgSurfaceEvent.Configure)
        {
            WaylandArgument serial = arguments[0];
            ConfigureSerial = serial.Unsigned;
            _xdgSurface.Send((uint)XdgSurfaceRequest.AckConfigure, new ReadOnlySpan<WaylandArgument>(&serial, 1));
            Size requested = RequestedSize();
            _logicalSize = new Size(_pendingWidth > 0 ? _pendingWidth : requested.Width,
                _pendingHeight > 0 ? _pendingHeight : requested.Height);
            _state = _pendingState;
            ApplyStartupSession();
            CaptionActions = _pendingCaptionActions;
            _systemTitleBar = _pendingSystemTitleBar;
            IsTiled = _pendingTiled;
            _configured = true;
            _presentation.Configured();
            PublishConfiguration();
            if (_active != _pendingActive)
            {
                _active = _pendingActive;
                _events.ActivationChanged(_active);
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _presentation.Dispose();
            _scaling.Dispose();
            RetireBackdrop();
            _dialog.Destroy((uint)XdgDialogV1Request.Destroy);
            _decoration.Destroy((uint)ZxdgToplevelDecorationV1Request.Destroy);
            // Compositors can save geometry when the XDG role goes away. Keep the session live through that request.
            _toplevel.Destroy((uint)XdgToplevelRequest.Destroy);
            RetireDesktopSession(remove: _desktopSession?.Retain != true);
            _xdgSurface.Destroy((uint)XdgSurfaceRequest.Destroy);
            _surface.Destroy((uint)WlSurfaceRequest.Destroy);
            _dialog.Dispose();
            _decoration.Dispose();
            _toplevel.Dispose();
            _xdgSurface.Dispose();
            _surface.Dispose();
        }
    }

    internal void ReleaseAfterDisconnect() => _presentation.ReleaseAfterDisconnect();

    private void ToplevelEvent(uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)XdgToplevelEvent.Configure)
        {
            _pendingWidth = arguments[0].Signed;
            _pendingHeight = arguments[1].Signed;
            var states = (WaylandArray*)arguments[2].Pointer;
            var values = new ReadOnlySpan<uint>((void*)states->Data, checked((int)(states->Size / sizeof(uint))));
            _pendingState = WaylandToplevelState.Confirmed(values);
            _pendingActive = values.Contains(4u);
            _pendingTiled = values.Contains(5u) || values.Contains(6u) || values.Contains(7u) || values.Contains(8u);
        }
        else if (opcode == (uint)XdgToplevelEvent.Close)
        {
            _events.CloseRequested();
        }
        else if (opcode == (uint)XdgToplevelEvent.WmCapabilities)
        {
            var capabilities = (WaylandArray*)arguments[0].Pointer;
            ReadCaptionActions(new((void*)capabilities->Data, checked((int)(capabilities->Size / sizeof(uint)))));
        }
        else if (opcode == (uint)XdgToplevelEvent.ConfigureBounds)
        {
            _suggestedBounds = arguments[0].Signed > 0 && arguments[1].Signed > 0
                ? new SizeF(arguments[0].Signed, arguments[1].Signed) : SizeF.Empty;
        }
    }

    private Result<PlatformException> Initialize()
    {
        WaylandArgument argument = default;
        nint surface = _globals.Compositor.Create((uint)WlCompositorRequest.CreateSurface,
            Connection.Protocols.WlSurface, new ReadOnlySpan<WaylandArgument>(&argument, 1), _globals.Compositor.Version);
        if (surface == 0)
        {
            return new(new PlatformException("Wayland could not allocate the window surface."));
        }

        _surface.Bind(surface);
        Span<WaylandArgument> role = stackalloc WaylandArgument[2];
        role[0].Pointer = 0;
        role[1].Pointer = surface;
        nint xdgSurface = _globals.Shell.Create((uint)XdgWmBaseRequest.GetXdgSurface,
            Connection.Protocols.XdgSurface, role, _globals.Shell.Version);
        if (xdgSurface == 0)
        {
            return new(new PlatformException("Wayland could not allocate the desktop surface role."));
        }

        _xdgSurface.Bind(xdgSurface);
        nint toplevel = _xdgSurface.Create((uint)XdgSurfaceRequest.GetToplevel,
            Connection.Protocols.XdgToplevel, new ReadOnlySpan<WaylandArgument>(&argument, 1), _xdgSurface.Version);
        if (toplevel == 0)
        {
            return new(new PlatformException("Wayland could not allocate the top-level window role."));
        }

        _toplevel.Bind(toplevel);
        // Before xdg_toplevel v5 these requests were available without capability events.
        CaptionActions = _toplevel.Version < 5 ? ClientCaptionActions.Standard : ClientCaptionActions.None;
        _pendingCaptionActions = CaptionActions;
        var scale = _scaling.Initialize();
        return scale.IsSuccess ? InitializeDecoration() : scale;
    }

    private Result<PlatformException> InitializeDecoration()
    {
        if (_globals.Decoration is not { IsBound: true } manager)
        {
            return default;
        }

        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        arguments[1].Pointer = _toplevel.Handle;
        nint decoration = manager.Create((uint)ZxdgDecorationManagerV1Request.GetToplevelDecoration,
            Connection.Protocols.ZxdgToplevelDecorationV1, arguments, manager.Version);
        if (decoration == 0)
        {
            return new(new PlatformException("Wayland could not allocate title-bar negotiation."));
        }

        _decoration.Bind(decoration);
        WaylandArgument mode = default;
        mode.Unsigned = _requestedDecoration;
        _decoration.Send((uint)ZxdgToplevelDecorationV1Request.SetMode, new ReadOnlySpan<WaylandArgument>(&mode, 1));
        return default;
    }

    private void PublishConfiguration()
    {
        if (!_disposed && _shown && _configured)
        {
            SurfaceConfiguration configuration = Configuration;
            _events.Configured(configuration);
        }
    }

    private Size RequestedSize() => WaylandWindowSizing.Requested(_requestedSize, _minimum, _maximum);

    private void SendSize(XdgToplevelRequest request, Size size)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Signed = size.Width;
        arguments[1].Signed = size.Height;
        _toplevel.Send((uint)request, arguments);
    }

    private void SendInteractive(XdgToplevelRequest request, nint seat, uint serial, uint edge)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[3];
        arguments[0].Pointer = seat;
        arguments[1].Unsigned = serial;
        arguments[2].Unsigned = edge;
        _toplevel.Send((uint)request, arguments[..(request == XdgToplevelRequest.Move ? 2 : 3)]);
    }

}
