using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

internal unsafe interface IWaylandEvents
{
    void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments);
}

// One reusable managed owner per native object role. In particular a window's
// frame callback rebinds this owner instead of allocating an object every frame.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandProxy : IDisposable
{
    [ThreadStatic]
    private static WaylandConnection? _dispatchConnection;

    [ThreadStatic]
    private static ExceptionDispatchInfo? _unassociatedFailure;

    private readonly WaylandConnection _connection;
    private readonly IWaylandEvents _events;
    private nint _handle;
    private uint _version;
    private bool _disposed;

    internal WaylandProxy(WaylandConnection connection, IWaylandEvents events)
    {
        _connection = connection;
        _events = events;
    }

    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_handle == 0)
            {
                throw new InvalidOperationException("The Wayland proxy has no bound native object.");
            }

            return _handle;
        }
    }

    internal uint Version => _version;

    internal bool IsBound => _handle != 0;

    internal void Bind(nint handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (handle == 0 || _handle != 0 || _connection.HasProxy(handle))
        {
            throw new ArgumentException("A proxy needs a new, nonzero native object and no previous binding.", nameof(handle));
        }

        bool registered = false;
        bool attached = false;
        try
        {
            _connection.RegisterProxy(handle, this);
            registered = true;
            if (WaylandNative.AddDispatcher(handle, (nint)(delegate* unmanaged[Cdecl]
                <nint, nint, uint, nint, WaylandArgument*, int>)&Dispatch, 0, 0) != 0)
            {
                throw new InvalidOperationException("A new Wayland proxy already had a native event dispatcher.");
            }

            _handle = handle;
            _version = WaylandNative.GetVersion(handle);
            attached = true;
        }
        finally
        {
            if (!attached)
            {
                if (registered)
                {
                    _connection.UnregisterProxy(handle);
                }

                WaylandNative.DestroyProxy(handle);
            }
        }
    }

    internal void Send(uint opcode, ReadOnlySpan<WaylandArgument> arguments)
    {
        nint handle = Handle;
        fixed (WaylandArgument* pointer = arguments)
        {
            // Non-constructor requests return null even when successful.
            _ = WaylandNative.MarshalArray(handle, opcode, 0, _version, 0, pointer);
        }
    }

    internal nint Create(uint opcode, nint nativeInterface, ReadOnlySpan<WaylandArgument> arguments, uint version)
    {
        nint handle = Handle;
        fixed (WaylandArgument* pointer = arguments)
        {
            return WaylandNative.MarshalArray(handle, opcode, nativeInterface, version, 0, pointer);
        }
    }

    internal void Destroy(uint? request = null)
    {
        if (_handle == 0)
        {
            return;
        }

        nint handle = _handle;
        _handle = 0;
        _connection.UnregisterProxy(handle);
        if (request is uint opcode)
        {
            // WL_MARSHAL_FLAG_DESTROY releases the local proxy as well as sending
            // the protocol destructor. It must not then be destroyed a second time.
            _ = WaylandNative.MarshalArray(handle, opcode, 0, _version, 1, null);
        }
        else
        {
            WaylandNative.DestroyProxy(handle);
        }
    }

    internal void DispatchEvent(uint opcode, WaylandArgument* arguments) => _events.OnWaylandEvent(this, opcode, arguments);

    internal static WaylandConnection? EnterDispatch(WaylandConnection connection)
    {
        WaylandConnection? previous = _dispatchConnection;
        _dispatchConnection = connection;
        return previous;
    }

    internal static void ExitDispatch(WaylandConnection? previous) => _dispatchConnection = previous;

    internal static void ThrowUnassociatedFailure()
    {
        ExceptionDispatchInfo? failure = _unassociatedFailure;
        _unassociatedFailure = null;
        failure?.Throw();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Destroy();
            _disposed = true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Dispatch(nint implementation, nint target, uint opcode, nint message, WaylandArgument* arguments)
    {
        WaylandConnection? connection = _dispatchConnection;
        try
        {
            if (connection is null)
            {
                throw new InvalidOperationException("A native Wayland event was dispatched outside its managed connection.");
            }

            connection.DispatchProxy(target, opcode, arguments);
        }
        catch (Exception error)
        {
            if (connection is null)
            {
                _unassociatedFailure ??= ExceptionDispatchInfo.Capture(error);
            }
            else
            {
                connection.RecordCallbackFailure(error);
            }
        }

        return 0;
    }
}
