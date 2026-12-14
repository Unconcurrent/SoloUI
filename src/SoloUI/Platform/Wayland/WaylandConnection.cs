using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

// The platform owns the connection. Disposal also destroys any remaining proxies.
// Native reads are paired explicitly so an eventfd/service wake can cancel a
// prepared Wayland read without blocking on a display that was not readable.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandConnection : IDisposable
{
    private readonly nint _display;
    private readonly WaylandProtocols _protocols;
    private readonly Dictionary<nint, WaylandProxy> _proxies = [];
    private ExceptionDispatchInfo? _callbackFailure;
    private bool _prepared;
    private bool _disposed;

    private WaylandConnection(nint display, WaylandProtocols protocols)
    {
        _display = display;
        _protocols = protocols;
    }

    internal nint Display
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _display;
        }
    }

    internal WaylandProtocols Protocols
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _protocols;
        }
    }

    internal int Descriptor => WaylandNative.GetDescriptor(Display);

    internal int Error => WaylandNative.GetError(Display);

    internal bool IsDisposed => _disposed;

    internal bool HasSessionRetirements { get; set; }

    internal bool TryBindSync(WaylandProxy callback)
    {
        RequireNoPreparedRead();
        WaylandArgument argument = default;
        nint handle = WaylandNative.MarshalArray(Display, (uint)WlDisplayRequest.Sync, Protocols.WlCallback, 1, 0, &argument);
        if (handle == 0)
        {
            return false;
        }

        callback.Bind(handle);
        return true;
    }

    internal static Result<WaylandConnection, Exception> Create()
    {
        var result = WaylandProtocols.Create();
        if (!result.IsSuccess)
        {
            return new(result.Error);
        }

        WaylandProtocols protocols = result.Value;
        nint display = 0;
        bool transferred = false;
        try
        {
            display = WaylandNative.Connect(null);
            if (display == 0)
            {
                return new(new Win32Exception(Marshal.GetLastPInvokeError()));
            }

            var connection = new WaylandConnection(display, protocols);
            transferred = true;
            return new(connection);
        }
        catch (DllNotFoundException error)
        {
            return new(error);
        }
        catch (EntryPointNotFoundException error)
        {
            return new(error);
        }
        finally
        {
            if (!transferred)
            {
                if (display != 0)
                {
                    WaylandNative.Disconnect(display);
                }

                protocols.Dispose();
            }
        }
    }

    internal int DispatchPending()
    {
        RequireNoPreparedRead();
        WaylandConnection? previous = WaylandProxy.EnterDispatch(this);
        int status;
        try
        {
            status = WaylandNative.DispatchPending(Display);
        }
        finally
        {
            WaylandProxy.ExitDispatch(previous);
        }

        ThrowCallbackFailure();
        return status;
    }

    internal bool HasProxy(nint handle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _proxies.ContainsKey(handle);
    }

    internal void RegisterProxy(nint handle, WaylandProxy proxy) => _proxies.Add(handle, proxy);

    internal void UnregisterProxy(nint handle) => _proxies.Remove(handle);

    internal void DispatchProxy(nint handle, uint opcode, WaylandArgument* arguments)
    {
        if (!_proxies.TryGetValue(handle, out WaylandProxy? proxy))
        {
            throw new InvalidOperationException("Wayland dispatched an event to an unknown proxy.");
        }

        proxy.DispatchEvent(opcode, arguments);
    }

    internal void RecordCallbackFailure(Exception error) => _callbackFailure ??= ExceptionDispatchInfo.Capture(error);

    internal void ThrowCallbackFailure()
    {
        WaylandProxy.ThrowUnassociatedFailure();
        ExceptionDispatchInfo? failure = _callbackFailure;
        _callbackFailure = null;
        failure?.Throw();
    }

    internal int Flush() => WaylandNative.Flush(Display);

    internal int PrepareRead()
    {
        RequireNoPreparedRead();
        int status = WaylandNative.PrepareRead(Display);
        _prepared = status == 0;
        return status;
    }

    internal int ReadEvents()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_prepared)
        {
            throw new InvalidOperationException("A Wayland read must be prepared before it is completed.");
        }

        _prepared = false;
        return WaylandNative.ReadEvents(_display);
    }

    internal void CancelRead()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_prepared)
        {
            _prepared = false;
            WaylandNative.CancelRead(_display);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            CancelRead();
            while (_proxies.Count != 0)
            {
                // Destroy removes the current entry. Do not advance this
                // enumerator after that mutation; disposal allocates no copy.
                using Dictionary<nint, WaylandProxy>.Enumerator remaining = _proxies.GetEnumerator();
                if (remaining.MoveNext())
                {
                    remaining.Current.Value.Dispose();
                }
            }

            _disposed = true;
            WaylandNative.Disconnect(_display);
            _protocols.Dispose();
        }
    }

    private void RequireNoPreparedRead()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_prepared)
        {
            throw new InvalidOperationException("Complete or cancel the prepared Wayland read before dispatching events.");
        }
    }
}
