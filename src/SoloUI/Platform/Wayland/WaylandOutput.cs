using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandOutput : IWaylandEvents, IDisposable
{
    private readonly WaylandDesktop _desktop;
    private readonly WaylandProxy _proxy;

    internal WaylandOutput(WaylandDesktop desktop)
    {
        _desktop = desktop;
        _proxy = new(desktop.Connection, this);
    }

    internal Result<Exception> Bind(WaylandRegistry registry, in WaylandGlobal global)
    {
        var result = registry.Bind(global, _desktop.Connection.Protocols.WlOutput, 4, _proxy);
        if (result.IsSuccess)
        {
            _desktop.OutputScales[_proxy.Handle] = 1;
        }

        return result;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)WlOutputEvent.Scale)
        {
            _desktop.OutputScales[_proxy.Handle] = Math.Max(1, arguments[0].Signed);
        }
        else if (opcode == (uint)WlOutputEvent.Done)
        {
            _desktop.OutputsChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_proxy.IsBound)
        {
            _desktop.OutputScales.Remove(_proxy.Handle);
        }

        if (_proxy.Version >= 3)
        {
            _proxy.Destroy((uint)WlOutputRequest.Release);
        }

        _proxy.Dispose();
    }
}
