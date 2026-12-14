using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandWindowIcons : IWaylandEvents
{
    private const int _fallbackSize = 96;
    private const int _maximumSize = 512;
    private const int _maximumSizes = 8;
    private readonly WaylandConnection _connection;
    private readonly List<int> _sizes = [];

    internal WaylandWindowIcons(WaylandConnection connection)
    {
        _connection = connection;
        Proxy = new(connection, this);
    }

    internal WaylandProxy Proxy { get; }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, Proxy) && opcode == (uint)XdgToplevelIconManagerV1Event.IconSize)
        {
            int size = arguments[0].Signed;
            if (size is > 0 and <= _maximumSize && _sizes.Count < _maximumSizes && !_sizes.Contains(size))
            {
                _sizes.Add(size);
            }
        }
    }

    internal bool Set(WaylandProxy toplevel, WaylandProxy sharedMemory, Icon? artwork)
    {
        if (!Proxy.IsBound) { return false; }
        if (artwork is null)
        {
            Assign(toplevel, 0);
            return true;
        }

        using var icon = new WaylandProxy(_connection, this);
        WaylandArgument create = default;
        nint handle = Proxy.Create((uint)XdgToplevelIconManagerV1Request.CreateIcon,
            _connection.Protocols.XdgToplevelIconV1, new ReadOnlySpan<WaylandArgument>(&create, 1), Proxy.Version);
        if (handle == 0) { return false; }
        icon.Bind(handle);

        var buffers = new List<WaylandShmBuffer>();
        try
        {
            IEnumerable<int> sizes = _sizes.Count > 0 ? _sizes : [_fallbackSize];
            foreach (int edge in sizes)
            {
                var buffer = new WaylandShmBuffer(_connection, events: null);
                buffers.Add(buffer);
                var size = new Size(edge, edge);
                if (!buffer.EnsureStorage(sharedMemory, size, 1).IsSuccess) { return false; }
                CopyArtwork(artwork, edge, buffer);
                AddBuffer(icon, buffer);
            }
            Assign(toplevel, icon.Handle);
            return true;
        }
        finally
        {
            // Icon buffers are immutable and the protocol does not use wl_buffer.release.
            var failures = default(CleanupFailures);
            failures.Capture(icon, static current => current.Destroy((uint)XdgToplevelIconV1Request.Destroy));
            foreach (var buffer in buffers) { failures.Capture(buffer, static current => current.Dispose()); }
            failures.ThrowIfAny();
        }
    }

    private static void CopyArtwork(Icon artwork, int edge, WaylandShmBuffer buffer)
    {
        using var image = new Bitmap(edge, edge);
        image.WritablePixels.Clear();
        var canvas = new Canvas(image);
        Rectangle[] damage = [new(0, 0, edge, edge)];
        canvas.BeginPaint(Point.Empty, 1, damage);
        try { canvas.DrawIconArtwork(artwork, 0, 0, edge, edge, edge / 24f, Color.Black); }
        finally { canvas.AbortPaint(); }
        buffer.CopyPixels(image.Pixels, damage);
    }

    private static void AddBuffer(WaylandProxy icon, WaylandShmBuffer buffer)
    {
        Span<WaylandArgument> args = stackalloc WaylandArgument[2];
        args[0].Pointer = buffer.Handle;
        args[1].Signed = 1;
        icon.Send((uint)XdgToplevelIconV1Request.AddBuffer, args);
    }

    private void Assign(WaylandProxy toplevel, nint icon)
    {
        Span<WaylandArgument> args = stackalloc WaylandArgument[2];
        args[0].Pointer = toplevel.Handle;
        args[1].Pointer = icon;
        Proxy.Send((uint)XdgToplevelIconManagerV1Request.SetIcon, args);
    }
}
