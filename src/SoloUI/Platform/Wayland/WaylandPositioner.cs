using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandPositioner : IWaylandEvents, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly WaylandProxy _proxy;

    internal WaylandPositioner(in WaylandWindowGlobals globals)
    {
        _globals = globals;
        _proxy = new WaylandProxy(globals.Connection, this);
    }

    internal WaylandProxy Proxy => _proxy;

    internal Result<PlatformException> Create(in PopupPlacement placement, Size parentSize, uint parentConfigure)
    {
        WaylandPopupGeometry geometry = WaylandPopupGeometry.Create(placement, parentSize);
        WaylandArgument argument = default;
        nint handle = _globals.Shell.Create((uint)XdgWmBaseRequest.CreatePositioner,
            _globals.Connection.Protocols.XdgPositioner, new ReadOnlySpan<WaylandArgument>(&argument, 1), _globals.Shell.Version);
        if (handle == 0)
        {
            return new(new PlatformException("Wayland could not allocate popup placement."));
        }

        _proxy.Bind(handle);
        Span<WaylandArgument> values = stackalloc WaylandArgument[4];
        values[0].Signed = geometry.Size.Width;
        values[1].Signed = geometry.Size.Height;
        _proxy.Send((uint)XdgPositionerRequest.SetSize, values[..2]);
        values[0].Signed = geometry.Anchor.X;
        values[1].Signed = geometry.Anchor.Y;
        values[2].Signed = geometry.Anchor.Width;
        values[3].Signed = geometry.Anchor.Height;
        _proxy.Send((uint)XdgPositionerRequest.SetAnchorRect, values);
        SendValue(XdgPositionerRequest.SetAnchor, geometry.AnchorPoint);
        SendValue(XdgPositionerRequest.SetGravity, geometry.Gravity);
        if (geometry.Offset != Point.Empty)
        {
            values[0].Signed = geometry.Offset.X;
            values[1].Signed = geometry.Offset.Y;
            _proxy.Send((uint)XdgPositionerRequest.SetOffset, values[..2]);
        }
        SendValue(XdgPositionerRequest.SetConstraintAdjustment, geometry.Adjustments);
        if (_proxy.Version >= 3)
        {
            _proxy.Send((uint)XdgPositionerRequest.SetReactive, []);
            values[0].Signed = parentSize.Width;
            values[1].Signed = parentSize.Height;
            _proxy.Send((uint)XdgPositionerRequest.SetParentSize, values[..2]);
            SendValue(XdgPositionerRequest.SetParentConfigure, parentConfigure);
        }

        return default;
    }

    internal void Destroy() => _proxy.Destroy((uint)XdgPositionerRequest.Destroy);

    public void Dispose()
    {
        Destroy();
        _proxy.Dispose();
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        // xdg_positioner has no events.
    }

    private void SendValue(XdgPositionerRequest request, uint value)
    {
        WaylandArgument argument = default;
        argument.Unsigned = value;
        _proxy.Send((uint)request, new ReadOnlySpan<WaylandArgument>(&argument, 1));
    }
}
