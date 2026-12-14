using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandPopup : IWaylandEvents, IWaylandPresentationHost, IWaylandScaleEvents,
    IWaylandPopupParent, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly IWaylandPopupParent _parent;
    private readonly ISurfaceEvents _events;
    private readonly WaylandProxy _surface;
    private readonly WaylandProxy _desktopSurface;
    private readonly WaylandProxy _popup;
    private readonly WaylandPositioner _positioner;
    private readonly WaylandSurfaceScale _scaling;
    private readonly WaylandPresentation _presentation;
    private PopupPlacement _placement;
    private Rectangle _pendingBounds;
    private Rectangle _bounds;
    private nint _grabSeat;
    private uint _grabSerial;
    private uint _repositionToken;
    private bool _shown;
    private bool _configured;
    private bool _dismissed;
    private bool _grabbed;
    private bool _repositionPending;
    private bool _disposed;

    private WaylandPopup(in WaylandWindowGlobals globals, IWaylandPopupParent parent,
        in PopupPlacement placement, ISurfaceEvents events)
    {
        _globals = globals;
        _parent = parent;
        _placement = placement;
        _events = events;
        _surface = new(globals.Connection, this);
        _desktopSurface = new(globals.Connection, this);
        _popup = new(globals.Connection, this);
        _positioner = new(globals);
        _scaling = new(globals, _surface, this);
        _presentation = new(this);
    }

    public WaylandConnection Connection => _globals.Connection;

    public WaylandProxy SharedMemory => _globals.SharedMemory;

    public WaylandProxy Surface => _surface;

    public WaylandProxy DesktopSurface => _desktopSurface;

    public float Scale => _scaling.Scale;

    public Size LogicalSize => _bounds.Size;

    public uint ConfigureSerial { get; private set; }

    public bool IsMapped => !_disposed && _shown && _presentation.IsMapped;

    public bool CanGrabChildPopup => IsMapped && _grabbed;

    internal int BufferCount => _presentation.BufferCount;

    internal bool HasLiveStorage => _presentation.HasLiveStorage;

    internal PlatformException? Failure { get; private set; }

    internal static Result<WaylandPopup, PlatformException> CreateShown(in WaylandWindowGlobals globals,
        IWaylandPopupParent parent, in PopupPlacement placement, nint seat, uint serial, ISurfaceEvents events)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(events);
        if (!ReferenceEquals(globals.Connection, parent.Connection))
        {
            throw new ArgumentException("A popup must use its parent's Wayland connection.", nameof(parent));
        }

        if (!parent.IsMapped)
        {
            return new(new PlatformException("The native popup parent is not mapped."));
        }

        if (placement.GrabsInput && (seat == 0 || !parent.CanGrabChildPopup))
        {
            return new(new PlatformException("The native popup parent cannot issue this grab."));
        }

        _ = WaylandPopupGeometry.Create(placement, parent.LogicalSize);
        var popup = new WaylandPopup(globals, parent, placement, events);
        bool transferred = false;
        try
        {
            var initialized = popup.Initialize();
            if (!initialized.IsSuccess)
            {
                return new(initialized.Error);
            }

            popup.Show(seat, serial);
            transferred = true;
            return new(popup);
        }
        finally
        {
            if (!transferred)
            {
                popup.Dispose();
            }
        }
    }

    // CreateShown has validated both the native parent and the issued seat before creating the role.
    private void Show(nint seat, uint serial)
    {
        if (_placement.GrabsInput)
        {
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = seat;
            arguments[1].Unsigned = serial;
            _popup.Send((uint)XdgPopupRequest.Grab, arguments);
            _grabSeat = seat;
            _grabSerial = serial;
            _grabbed = true;
        }

        _shown = true;
        _surface.Send((uint)WlSurfaceRequest.Commit, []);
    }

    internal Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_popup.Version < 3 || placement.GrabsInput != _placement.GrabsInput)
        {
            return new(new PlatformException("The native popup requires recreation for this placement change."));
        }

        _ = WaylandPopupGeometry.Create(placement, _parent.LogicalSize);
        var previous = _placement;
        _placement = placement;
        if (!_presentation.IsMapped)
        {
            _repositionPending = true;
            return default;
        }

        var result = SendReposition();
        if (!result.IsSuccess)
        {
            _placement = previous;
        }
        return result;
    }

    private Result<PlatformException> SendReposition()
    {
        var created = _positioner.Create(_placement, _parent.LogicalSize, _parent.ConfigureSerial);
        if (!created.IsSuccess)
        {
            return created;
        }

        try
        {
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = _positioner.Proxy.Handle;
            arguments[1].Unsigned = ++_repositionToken;
            _popup.Send((uint)XdgPopupRequest.Reposition, arguments);
            return default;
        }
        finally
        {
            _positioner.Destroy();
        }
    }

    internal bool TryGetGrabSerial(nint seat, out uint serial)
    {
        serial = 0;
        WaylandPopup current = this;
        while (!current._disposed && !current._dismissed && current._grabbed && current._grabSeat == seat)
        {
            serial = current._grabSerial;
            if (current._parent is not WaylandPopup ancestor)
            {
                return current._parent.IsMapped;
            }

            current = ancestor;
        }

        return false;
    }

    internal void RequestFrame() => _presentation.RequestFrame();

    internal void OutputsChanged() => _scaling.OutputsChanged();

    internal bool TryPresent(PresentationTracker tracker, ReadOnlySpan<byte> pixels)
    {
        bool presented = _presentation.TryPresent(tracker, pixels);
        if (presented && _repositionPending)
        {
            _repositionPending = false;
            var repositioned = SendReposition();
            if (!repositioned.IsSuccess)
            {
                Dismiss(repositioned.Error);
            }
        }

        return presented;
    }

    internal void EmitPending()
    {
        if (!_disposed)
        {
            _presentation.EmitReady();
        }
    }

    public void PrepareCommit()
    {
        _scaling.ApplyGeometry(_bounds.Size);
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        arguments[0].Signed = 0;
        arguments[1].Signed = 0;
        arguments[2].Signed = _bounds.Width;
        arguments[3].Signed = _bounds.Height;
        _desktopSurface.Send((uint)XdgSurfaceRequest.SetWindowGeometry, arguments);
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
        // The adapter retains disposed roles until HasLiveStorage is false.
    }

    public void ScaleChanged() => PublishConfiguration();

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _surface))
        {
            _scaling.SurfaceEvent(opcode, arguments);
        }
        else if (ReferenceEquals(proxy, _popup))
        {
            PopupEvent(opcode, arguments);
        }
        else if (ReferenceEquals(proxy, _desktopSurface) && opcode == (uint)XdgSurfaceEvent.Configure)
        {
            WaylandArgument serial = arguments[0];
            ConfigureSerial = serial.Unsigned;
            _desktopSurface.Send((uint)XdgSurfaceRequest.AckConfigure, new ReadOnlySpan<WaylandArgument>(&serial, 1));
            _bounds = _pendingBounds;
            _configured = true;
            _presentation.Configured();
            PublishConfiguration();
            if (_shown)
            {
                _events.Placed(_bounds);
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
            _positioner.Dispose();
            _popup.Destroy((uint)XdgPopupRequest.Destroy);
            _desktopSurface.Destroy((uint)XdgSurfaceRequest.Destroy);
            _surface.Destroy((uint)WlSurfaceRequest.Destroy);
            _popup.Dispose();
            _desktopSurface.Dispose();
            _surface.Dispose();
        }
    }

    internal void ReleaseAfterDisconnect() => _presentation.ReleaseAfterDisconnect();

    private Result<PlatformException> Initialize()
    {
        WaylandArgument argument = default;
        nint surface = _globals.Compositor.Create((uint)WlCompositorRequest.CreateSurface,
            Connection.Protocols.WlSurface, new ReadOnlySpan<WaylandArgument>(&argument, 1), _globals.Compositor.Version);
        if (surface == 0)
        {
            return new(new PlatformException("Wayland could not allocate the popup surface."));
        }

        _surface.Bind(surface);
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[3];
        arguments[0].Pointer = 0;
        arguments[1].Pointer = surface;
        nint desktop = _globals.Shell.Create((uint)XdgWmBaseRequest.GetXdgSurface,
            Connection.Protocols.XdgSurface, arguments[..2], _globals.Shell.Version);
        if (desktop == 0)
        {
            return new(new PlatformException("Wayland could not allocate the popup desktop surface."));
        }

        _desktopSurface.Bind(desktop);
        var positioned = _positioner.Create(_placement, _parent.LogicalSize, _parent.ConfigureSerial);
        if (!positioned.IsSuccess)
        {
            return positioned;
        }

        arguments[1].Pointer = _parent.DesktopSurface.Handle;
        arguments[2].Pointer = _positioner.Proxy.Handle;
        nint popup = _desktopSurface.Create((uint)XdgSurfaceRequest.GetPopup, Connection.Protocols.XdgPopup,
            arguments, _desktopSurface.Version);
        _positioner.Destroy();
        if (popup == 0)
        {
            return new(new PlatformException("Wayland could not allocate the popup role."));
        }

        _popup.Bind(popup);
        return _scaling.Initialize();
    }

    private void PopupEvent(uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)XdgPopupEvent.Configure)
        {
            _pendingBounds = new Rectangle(arguments[0].Signed, arguments[1].Signed,
                arguments[2].Signed, arguments[3].Signed);
        }
        else if (opcode == (uint)XdgPopupEvent.PopupDone)
        {
            Dismiss();
        }
    }

    private void PublishConfiguration()
    {
        if (!_disposed && _shown && _configured)
        {
            var configuration = new SurfaceConfiguration(_bounds.Size, WaylandWindowSizing.Pixels(_bounds.Size, Scale),
                Scale, WindowState.Normal, false, SizeF.Empty);
            _events.Configured(configuration);
        }
    }

    private void Dismiss(PlatformException? refusal = null)
    {
        if (!_dismissed)
        {
            _dismissed = true;
            _shown = false;
            _grabbed = false;
            _configured = false;
            _presentation.Unmapped();
            _events.Dismissed(refusal);
        }
    }
}
