using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandCursorSlot : IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly WaylandProxy _surface;
    private readonly WaylandProxy _viewport;

    internal WaylandCursorSlot(in WaylandWindowGlobals globals, IWaylandEvents events, IWaylandBufferEvents releases)
    {
        _globals = globals;
        _surface = new(globals.Connection, events);
        _viewport = new(globals.Connection, events);
        Buffer = new(globals.Connection, releases);
    }

    internal WaylandShmBuffer Buffer { get; }

    internal object? Owner { get; set; }

    internal nint Identity { get; set; }

    internal WaylandCursorGeometry Geometry { get; set; }

    internal long LastUse { get; set; }

    internal Result<PlatformException> Prepare(WaylandPointer pointer, ReadOnlySpan<byte> pixels, in WaylandCursorGeometry geometry)
    {
        Owner = null;
        var surface = EnsureSurface(geometry.UsesViewport);
        if (!surface.IsSuccess)
        {
            return surface;
        }

        var storage = Buffer.EnsureStorage(_globals.SharedMemory, geometry.BufferSize, 1);
        if (!storage.IsSuccess)
        {
            return storage;
        }

        Span<Rectangle> damage = stackalloc Rectangle[1];
        damage[0] = new Rectangle(Point.Empty, geometry.BufferSize);
        Buffer.CopyPixels(pixels, damage);
        Select(pointer, geometry);
        WaylandArgument scale = default;
        scale.Signed = geometry.BufferScale;
        if (_surface.Version >= 3)
        {
            _surface.Send((uint)WlSurfaceRequest.SetBufferScale, new ReadOnlySpan<WaylandArgument>(&scale, 1));
        }

        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        if (geometry.UsesViewport)
        {
            arguments[0].Signed = geometry.SurfaceSize.Width;
            arguments[1].Signed = geometry.SurfaceSize.Height;
            _viewport.Send((uint)WpViewportRequest.SetDestination, arguments[..2]);
        }

        arguments[0].Pointer = Buffer.Handle;
        arguments[1].Signed = 0;
        arguments[2].Signed = 0;
        _surface.Send((uint)WlSurfaceRequest.Attach, arguments[..3]);
        arguments[0].Signed = 0;
        arguments[1].Signed = 0;
        arguments[2].Signed = _surface.Version >= 4 ? geometry.BufferSize.Width : geometry.SurfaceSize.Width;
        arguments[3].Signed = _surface.Version >= 4 ? geometry.BufferSize.Height : geometry.SurfaceSize.Height;
        _surface.Send(_surface.Version >= 4 ? (uint)WlSurfaceRequest.DamageBuffer : (uint)WlSurfaceRequest.Damage, arguments);
        Buffer.MarkBusy();
        _surface.Send((uint)WlSurfaceRequest.Commit, []);
        return default;
    }

    internal void Select(WaylandPointer pointer, in WaylandCursorGeometry geometry)
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        arguments[0].Unsigned = pointer.EnterSerial;
        arguments[1].Pointer = _surface.Handle;
        arguments[2].Signed = geometry.HotSpot.X;
        arguments[3].Signed = geometry.HotSpot.Y;
        pointer.Proxy.Send((uint)WlPointerRequest.SetCursor, arguments);
    }

    internal void Retire()
    {
        Owner = null;
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[3];
        arguments.Clear();
        _surface.Send((uint)WlSurfaceRequest.Attach, arguments);
        _surface.Send((uint)WlSurfaceRequest.Commit, []);
    }

    public void Dispose()
    {
        Owner = null;
        _viewport.Destroy((uint)WpViewportRequest.Destroy);
        _surface.Destroy((uint)WlSurfaceRequest.Destroy);
        _viewport.Dispose();
        _surface.Dispose();
        Buffer.Dispose();
    }

    private Result<PlatformException> EnsureSurface(bool viewport)
    {
        if (!_surface.IsBound)
        {
            WaylandArgument argument = default;
            nint handle = _globals.Compositor.Create((uint)WlCompositorRequest.CreateSurface,
                _globals.Connection.Protocols.WlSurface, new ReadOnlySpan<WaylandArgument>(&argument, 1), _globals.Compositor.Version);
            if (handle == 0)
            {
                return new(new PlatformException("Wayland could not allocate a cursor image surface."));
            }

            _surface.Bind(handle);
        }

        if (viewport && !_viewport.IsBound)
        {
            WaylandProxy manager = _globals.Viewporter ?? throw new InvalidOperationException("No cursor viewporter is bound.");
            Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
            arguments[0].Pointer = 0;
            arguments[1].Pointer = _surface.Handle;
            nint handle = manager.Create((uint)WpViewporterRequest.GetViewport,
                _globals.Connection.Protocols.WpViewport, arguments, manager.Version);
            if (handle == 0)
            {
                return new(new PlatformException("Wayland could not allocate the cursor image viewport."));
            }

            _viewport.Bind(handle);
        }

        return default;
    }
}
