using System.Drawing;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Monitors
{
    private readonly List<(uint Id, XcbCookie Cookie)> _controllers = [];
    private readonly List<X11Monitor> _legacy = [];

    private void QueueControllers(nint reply)
    {
        _legacy.Clear();
        uint timestamp = ((uint*)reply)[3];
        int count = ((ushort*)reply)[8];
        uint* ids = (uint*)XcbExtensions.ResourceControllers(reply);
        for (int index = 0; index < count; index++)
        {
            uint id = ids[index];
            _controllers.Add((id, XcbExtensions.Controller(connection.Handle, id, timestamp)));
        }

        if (count == 0)
        {
            CommitLegacy();
        }
    }

    private Result<PlatformException> PumpControllers()
    {
        if (_controllers.Count == 0)
        {
            return default;
        }

        for (int index = _controllers.Count - 1; index >= 0; index--)
        {
            var controller = _controllers[index];
            if (XcbExtensions.PollReply(connection.Handle, controller.Cookie.Sequence, out nint reply, out nint error) == 0)
            {
                continue;
            }

            _controllers.RemoveAt(index);
            try
            {
                // Hotplug may invalidate the resource timestamp or remove one
                // controller while its query is pending. Refresh the graph;
                // never publish that partial graph as a final monitor snapshot.
                if (error != 0 || reply == 0 || ((byte*)reply)[1] != 0)
                {
                    _dirty = true;
                    continue;
                }

                if (((uint*)reply)[5] != 0 && ((ushort*)reply)[8] > 0 && ((ushort*)reply)[9] > 0)
                {
                    var bounds = new Rectangle(((short*)reply)[6], ((short*)reply)[7],
                        ((ushort*)reply)[8], ((ushort*)reply)[9]);
                    if (!_legacy.Any(monitor => monitor.Pixels == bounds))
                    {
                        _legacy.Add(new(controller.Id, false, bounds, SizeF.Empty));
                    }
                }
            }
            finally
            {
                XcbNative.Free(error);
                XcbNative.Free(reply);
            }
        }

        if (_controllers.Count == 0)
        {
            if (!_dirty)
            {
                CommitLegacy();
            }
            else
            {
                _dirty = false;
                Refresh();
            }
        }

        return default;
    }

    private void CommitLegacy()
    {
        // Stable controller order avoids a false change when replies arrive in
        // a different order. Cloned outputs with the same rectangle count once.
        _legacy.Sort(static (left, right) => left.Name.CompareTo(right.Name));
        var monitors = _legacy.ToArray();
        if (!_monitors.AsSpan().SequenceEqual(monitors))
        {
            _monitors = monitors;
            Changed?.Invoke();
        }
    }
}
