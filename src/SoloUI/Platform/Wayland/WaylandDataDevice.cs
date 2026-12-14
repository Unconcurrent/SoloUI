using System.Runtime.Versioning;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

// Selection ownership is per seat. Transfer descriptors join the existing
// display poll; there is no worker, blocking read or nested framework loop.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandDataDevice : IWaylandEvents, IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly WaylandSeatContext _context;
    private readonly WaylandProxy _manager;
    private readonly WaylandProxy _proxy;
    private readonly LinuxPipeTransfers _transfers;
    private readonly Dictionary<nint, WaylandDataOffer> _offers = [];
    private WaylandDragTarget? _target;
    private WaylandDataOffer? _refusedHover;
    private WaylandDataSource? _drag;

    internal WaylandDataDevice(WaylandConnection connection, WaylandSeatContext context,
        WaylandProxy manager, LinuxPipeTransfers transfers)
    {
        _connection = connection;
        _context = context;
        _manager = manager;
        _transfers = transfers;
        _proxy = new(connection, this);
        _clipboardSync = new(connection, this);
        _context.DragPressReleased = CancelReleasedToolboxPress;
        _toolboxOffers = new(RetireToolboxOffer);
    }

    internal PlatformException? Failure { get; private set; }

    internal void Initialize()
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        arguments[1].Pointer = _context.Seat.Handle;
        nint handle = _manager.Create((uint)WlDataDeviceManagerRequest.GetDataDevice,
            _connection.Protocols.WlDataDevice, arguments, _manager.Version);
        if (handle == 0)
        {
            Failure = new PlatformException("Wayland could not create the seat data device.");
            return;
        }

        _proxy.Bind(handle);
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _clipboardSync))
        {
            CompleteClipboardObservation();
            return;
        }

        switch ((WlDataDeviceEvent)opcode)
        {
            case WlDataDeviceEvent.DataOffer:
                var offer = new WaylandDataOffer(_connection, _transfers, arguments[0].Pointer);
                _offers.Add(offer.Handle, offer);
                break;
            case WlDataDeviceEvent.Selection:
                UpdateSelection(arguments[0].Pointer);
                break;
            case WlDataDeviceEvent.Enter:
                EnterDrag(arguments);
                break;
            case WlDataDeviceEvent.Motion:
                var position = new System.Drawing.PointF(arguments[1].Signed / 256f, arguments[2].Signed / 256f);
                _target?.Motion(position);
                _toolboxOffers.Hover?.Motion(position);
                break;
            case WlDataDeviceEvent.Drop:
                _target?.Drop();
                _toolboxOffers.Drop(static target => target.Drop());
                break;
            case WlDataDeviceEvent.Leave:
                _target?.Leave();
                _toolboxOffers.Leave();
                RetireRefusedHover();
                break;
        }
    }

    private void Retire(WaylandDataOffer? old, WaylandDataOffer? replacement)
    {
        if (old is not null && !ReferenceEquals(old, replacement))
        {
            _offers.Remove(old.Handle);
            old.Dispose();
        }
    }

    public void Dispose()
    {
        var failures = default(CleanupFailures);
        _context.DragPressReleased = null;
        failures.Capture(_toolboxOffers, static offers => offers.Leave());
        failures.Capture(_toolboxOffers, static offers => offers.FinishDelivery());
        failures.Capture(this, static device => device.RetireTarget());
        failures.Capture(this, static device => device.RetireRefusedHover());
        var drag = _drag;
        _drag = null;
        if (drag is not null)
        {
            failures.Capture(drag, static source => source.Dispose());
        }

        ReleaseClipboard(ref failures);
        foreach (var offer in _offers.Values)
        {
            failures.Capture(offer, static current => current.Dispose());
        }

        _offers.Clear();

        if (_proxy.Version >= 2)
        {
            failures.Capture(_proxy, static proxy => proxy.Destroy((uint)WlDataDeviceRequest.Release));
        }

        failures.Capture(_proxy, static proxy => proxy.Dispose());
        failures.ThrowIfAny();
    }
}
