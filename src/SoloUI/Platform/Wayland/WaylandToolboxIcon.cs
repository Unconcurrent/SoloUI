using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandToolboxIcon : IWaylandEvents, IDisposable
{
    private readonly WaylandProxy _surface;
    private readonly WaylandProxy _viewport;
    private readonly WaylandShmBuffer _buffer;
    private readonly WaylandCursorGeometry _geometry;
    private bool _visible;
    private bool _positioned;

    private WaylandToolboxIcon(WaylandConnection connection, in WaylandCursorGeometry geometry)
    {
        _geometry = geometry;
        _surface = new(connection, this);
        _viewport = new(connection, this);
        _buffer = new(connection, events: null);
    }

    internal nint Handle => _surface.Handle;

    internal static Result<WaylandToolboxIcon, PlatformException> Create(
        in WaylandWindowGlobals globals, ToolboxDragVisual visual, float scale)
    {
        var size = new Size(visual.Image.Width, visual.Image.Height);
        var geometry = WaylandCursorGeometry.FromPixels(size, visual.Hotspot, scale, globals.Viewporter is { IsBound: true });
        var icon = new WaylandToolboxIcon(globals.Connection, geometry);
        bool transferred = false;
        try
        {
            var result = icon.Initialize(globals, visual.Image);
            if (!result.IsSuccess) { return new(result.Error); }

            transferred = true;
            return new(icon);
        }
        finally
        {
            if (!transferred) { icon.Dispose(); }
        }
    }

    private Result<PlatformException> Initialize(in WaylandWindowGlobals globals, Bitmap image)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        nint surface = globals.Compositor.Create((uint)WlCompositorRequest.CreateSurface,
            globals.Connection.Protocols.WlSurface, arguments[..1], globals.Compositor.Version);
        if (surface == 0) { return new(new PlatformException("Wayland could not allocate a drag icon surface.")); }
        _surface.Bind(surface);

        if (_geometry.UsesViewport)
        {
            var manager = globals.Viewporter ?? throw new InvalidOperationException("No drag icon viewporter is bound.");
            arguments[1].Pointer = surface;
            nint viewport = manager.Create((uint)WpViewporterRequest.GetViewport,
                globals.Connection.Protocols.WpViewport, arguments, manager.Version);
            if (viewport == 0) { return new(new PlatformException("Wayland could not allocate a drag icon viewport.")); }
            _viewport.Bind(viewport);
            arguments[0].Signed = _geometry.SurfaceSize.Width;
            arguments[1].Signed = _geometry.SurfaceSize.Height;
            _viewport.Send((uint)WpViewportRequest.SetDestination, arguments);
        }
        else if (_geometry.BufferScale > 1)
        {
            arguments[0].Signed = _geometry.BufferScale;
            _surface.Send((uint)WlSurfaceRequest.SetBufferScale, arguments[..1]);
        }

        var storage = _buffer.EnsureStorage(globals.SharedMemory, _geometry.BufferSize, 1);
        if (!storage.IsSuccess) { return storage; }
        ReadOnlySpan<byte> pixels = image.Pixels;
        if (_geometry.ContentOffset != Point.Empty || _geometry.ContentSize != _geometry.BufferSize)
        {
            var padded = new byte[Bitmap.GetPixelLength(_geometry.BufferSize.Width, _geometry.BufferSize.Height)];
            WaylandCursorPixels.Pad(pixels, padded, _geometry);
            pixels = padded;
        }
        Span<Rectangle> damage = stackalloc Rectangle[1] { new(Point.Empty, _geometry.BufferSize) };
        _buffer.CopyPixels(pixels, damage);
        return default;
    }

    internal void SetVisible(bool visible)
    {
        if (_visible == visible) { return; }

        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        arguments.Clear();
        if (visible && !_positioned)
        {
            if (_surface.Version >= 5)
            {
                arguments[0].Signed = -_geometry.HotSpot.X;
                arguments[1].Signed = -_geometry.HotSpot.Y;
                _surface.Send((uint)WlSurfaceRequest.Offset, arguments[..2]);
                arguments[1].Signed = 0;
            }
            else
            {
                arguments[1].Signed = -_geometry.HotSpot.X;
                arguments[2].Signed = -_geometry.HotSpot.Y;
            }
            _positioned = true;
        }

        arguments[0].Pointer = visible ? _buffer.Handle : 0;
        _surface.Send((uint)WlSurfaceRequest.Attach, arguments[..3]);
        if (visible)
        {
            arguments[0].Signed = 0;
            arguments[1].Signed = 0;
            arguments[2].Signed = _surface.Version >= 4 ? _geometry.BufferSize.Width : _geometry.SurfaceSize.Width;
            arguments[3].Signed = _surface.Version >= 4 ? _geometry.BufferSize.Height : _geometry.SurfaceSize.Height;
            _surface.Send(_surface.Version >= 4 ? (uint)WlSurfaceRequest.DamageBuffer : (uint)WlSurfaceRequest.Damage, arguments);
        }

        _surface.Send((uint)WlSurfaceRequest.Commit, []);
        _visible = visible;
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        // A drag icon has no input route.
    }

    public void Dispose()
    {
        _viewport.Destroy((uint)WpViewportRequest.Destroy);
        _surface.Destroy((uint)WlSurfaceRequest.Destroy);
        // The immutable buffer is never rewritten or returned to a reusable slot.
        _buffer.Dispose();
    }
}
