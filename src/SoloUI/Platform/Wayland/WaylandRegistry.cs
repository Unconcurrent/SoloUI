using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

internal readonly record struct WaylandGlobal(uint Name, string Interface, uint Version);

internal interface IWaylandRegistryEvents
{
    void GlobalAdded(in WaylandGlobal global);

    void GlobalRemoved(in WaylandGlobal global);
}

// Discovery is asynchronous. Its barrier records the end of the initial registry
// burst; objects bound during that burst may deliver their own events afterwards.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandRegistry : IWaylandEvents, IDisposable
{
    private readonly WaylandConnection _connection;
    private readonly WaylandProxy _registry;
    private readonly WaylandProxy _barrier;
    private readonly List<WaylandGlobal> _globals = [];
    private readonly IWaylandRegistryEvents? _events;

    internal WaylandRegistry(WaylandConnection connection, IWaylandRegistryEvents? events = null)
    {
        _connection = connection;
        _events = events;
        _registry = new WaylandProxy(connection, this);
        _barrier = new WaylandProxy(connection, this);
    }

    internal bool Ready { get; private set; }

    internal IReadOnlyList<WaylandGlobal> Globals => _globals;

    internal Result<Exception> Start()
    {
        if (_registry.IsBound)
        {
            throw new InvalidOperationException("Wayland registry discovery was already started.");
        }

        WaylandArgument argument = default;
        nint registry = WaylandNative.MarshalArray(_connection.Display, (uint)WlDisplayRequest.GetRegistry,
            _connection.Protocols.WlRegistry, 1, 0, &argument);
        if (registry == 0)
        {
            return new(new PlatformException("Wayland could not create the registry object."));
        }

        _registry.Bind(registry);
        if (!_connection.TryBindSync(_barrier))
        {
            _registry.Destroy();
            return new(new PlatformException("Wayland could not create the registry synchronization callback."));
        }

        return default;
    }

    internal bool TryGet(string name, out WaylandGlobal global)
    {
        for (int index = 0; index < _globals.Count; index++)
        {
            if (string.Equals(_globals[index].Interface, name, StringComparison.Ordinal))
            {
                global = _globals[index];
                return true;
            }
        }

        global = default;
        return false;
    }

    internal Result<Exception> Bind(in WaylandGlobal global, nint nativeInterface, uint maximumVersion, WaylandProxy target)
    {
        if (nativeInterface == 0 || maximumVersion == 0)
        {
            throw new ArgumentException("Binding needs an interface and at least protocol version one.", nameof(nativeInterface));
        }

        var metadata = (WaylandInterface*)nativeInterface;
        string? name = Marshal.PtrToStringUTF8((nint)metadata->Name);
        if (!string.Equals(name, global.Interface, StringComparison.Ordinal))
        {
            throw new ArgumentException("The binding metadata names a different global interface.", nameof(nativeInterface));
        }

        if (!_globals.Contains(global))
        {
            return new(new PlatformException("The requested Wayland global is no longer available."));
        }

        uint version = Math.Min(global.Version, Math.Min(maximumVersion, (uint)metadata->Version));
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        arguments[0].Unsigned = global.Name;
        arguments[1].Pointer = (nint)metadata->Name;
        arguments[2].Unsigned = version;
        arguments[3].Pointer = 0;
        nint handle = _registry.Create((uint)WlRegistryRequest.Bind, nativeInterface, arguments, version);
        if (handle == 0)
        {
            return new(new PlatformException("Wayland could not allocate the requested global object."));
        }

        target.Bind(handle);
        return default;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _barrier))
        {
            Ready = true;
            _barrier.Destroy();
            return;
        }

        if (opcode == (uint)WlRegistryEvent.Global)
        {
            string name = Marshal.PtrToStringUTF8(arguments[1].Pointer)
                ?? throw new InvalidDataException("Wayland announced a global without an interface name.");
            var global = new WaylandGlobal(arguments[0].Unsigned, name, arguments[2].Unsigned);
            _globals.Add(global);
            _events?.GlobalAdded(global);
        }
        else if (opcode == (uint)WlRegistryEvent.GlobalRemove)
        {
            for (int index = 0; index < _globals.Count; index++)
            {
                WaylandGlobal global = _globals[index];
                if (global.Name == arguments[0].Unsigned)
                {
                    _globals.RemoveAt(index);
                    _events?.GlobalRemoved(global);
                    break;
                }
            }
        }
    }

    public void Dispose()
    {
        _barrier.Dispose();
        _registry.Dispose();
    }
}
