using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

// Monitor requests are polled between turns. Repeated notifications coalesce
// while a reply is pending, then refresh again so an older reply cannot be final.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Monitors(X11Connection connection, bool legacyQuery) : IDisposable
{
    private XcbCookie _pending;
    private bool _dirty;
    private bool _disposed;
    private bool _modern;
    private X11Monitor[] _monitors = [];

    internal ReadOnlySpan<X11Monitor> Current => _monitors;

    internal byte FirstEvent { get; private set; }

    internal Action? Changed { get; set; }

    internal Result<PlatformException> Start()
    {
        var extension = X11Extensions.Require(connection, "RANDR");
        if (!extension.IsSuccess)
        {
            return new(extension.Error);
        }

        FirstEvent = extension.Value.FirstEvent;
        nint reply = XcbExtensions.RandrVersionReply(connection.Handle,
            XcbExtensions.RandrVersion(connection.Handle, 1, 5), out nint error);
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply == 0 || ((uint*)reply)[2] < 1
                || (((uint*)reply)[2] == 1 && ((uint*)reply)[3] < 2))
            {
                return new(new PlatformException("SoloUI requires XRandR 1.2 monitor information."));
            }

            _modern = !legacyQuery && (((uint*)reply)[2] > 1 || ((uint*)reply)[3] >= 5);
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }

        ushort notifications = (ushort)(1 | 2 | 4 | (_modern ? 64 : 0));
        var selected = connection.Check(XcbExtensions.RandrSelect(connection.Handle, connection.Screen.Root, notifications));
        if (selected.IsSuccess)
        {
            Refresh();
        }

        return selected;
    }

    internal void Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pending.Sequence != 0 || _controllers.Count != 0)
        {
            _dirty = true;
            return;
        }

        _pending = _modern ? XcbExtensions.RandrMonitors(connection.Handle, connection.Screen.Root, 1)
            : XcbExtensions.RandrResources(connection.Handle, connection.Screen.Root);
    }

    internal Result<PlatformException> Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pending.Sequence == 0)
        {
            return PumpControllers();
        }

        if (XcbExtensions.PollReply(connection.Handle, _pending.Sequence, out nint reply, out nint error) == 0)
        {
            return default;
        }

        _pending = default;
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply == 0)
            {
                return new(new PlatformException("The X11 monitor request lost its connection."));
            }

            if (!_modern)
            {
                QueueControllers(reply);
                return default;
            }

            var iterator = XcbExtensions.MonitorIterator(reply);
            var monitors = new X11Monitor[iterator.Remaining];
            for (int index = 0; index < monitors.Length; index++)
            {
                byte* data = (byte*)iterator.Data;
                monitors[index] = new(*(uint*)data, data[4] != 0,
                    new Rectangle(*(short*)(data + 8), *(short*)(data + 10), *(ushort*)(data + 12), *(ushort*)(data + 14)),
                    new SizeF(*(uint*)(data + 16), *(uint*)(data + 20)));
                XcbExtensions.NextMonitor(ref iterator);
            }

            if (!_monitors.AsSpan().SequenceEqual(monitors))
            {
                _monitors = monitors;
                Changed?.Invoke();
            }
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
            if (_dirty && !_disposed && _controllers.Count == 0)
            {
                _dirty = false;
                Refresh();
            }
        }

        return default;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Changed = null;
            foreach (var controller in _controllers)
            {
                XcbExtensions.DiscardReply(connection.Handle, controller.Cookie.Sequence);
            }

            _controllers.Clear();
            if (_pending.Sequence != 0)
            {
                XcbExtensions.DiscardReply(connection.Handle, _pending.Sequence);
                _pending = default;
            }
        }
    }
}

internal readonly record struct X11Monitor(uint Name, bool Primary, Rectangle Pixels, SizeF Millimeters);
