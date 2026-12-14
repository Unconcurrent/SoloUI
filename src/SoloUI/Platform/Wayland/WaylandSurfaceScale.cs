using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

internal interface IWaylandScaleEvents
{
    void ScaleChanged();
}

// Surface-local scale negotiation. Input remains in compositor logical units;
// this object controls only pixel extent and buffer-to-surface geometry.
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandSurfaceScale : IWaylandEvents, IDisposable
{
    private readonly WaylandWindowGlobals _globals;
    private readonly WaylandProxy _surface;
    private readonly WaylandProxy _viewport;
    private readonly WaylandProxy _fractional;
    private readonly IWaylandScaleEvents _events;
    private readonly List<nint> _outputs = [];
    private float _fractionalScale;
    private int _preferredWholeScale;

    internal WaylandSurfaceScale(in WaylandWindowGlobals globals, WaylandProxy surface, IWaylandScaleEvents events)
    {
        _globals = globals;
        _surface = surface;
        _events = events;
        _viewport = new WaylandProxy(globals.Connection, this);
        _fractional = new WaylandProxy(globals.Connection, this);
    }

    internal float Scale { get; private set; } = 1;

    internal Result<PlatformException> Initialize()
    {
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[2];
        arguments[0].Pointer = 0;
        arguments[1].Pointer = _surface.Handle;
        if (_globals.Viewporter is { IsBound: true } viewporter)
        {
            nint viewport = viewporter.Create((uint)WpViewporterRequest.GetViewport,
                _globals.Connection.Protocols.WpViewport, arguments, viewporter.Version);
            if (viewport == 0)
            {
                return new(new PlatformException("Wayland could not allocate the surface viewport."));
            }

            _viewport.Bind(viewport);
        }

        if (_viewport.IsBound && _globals.FractionalScale is { IsBound: true } manager)
        {
            nint fractional = manager.Create((uint)WpFractionalScaleManagerV1Request.GetFractionalScale,
                _globals.Connection.Protocols.WpFractionalScaleV1, arguments, manager.Version);
            if (fractional == 0)
            {
                return new(new PlatformException("Wayland could not allocate fractional scale negotiation."));
            }

            _fractional.Bind(fractional);
        }

        return default;
    }

    internal void SurfaceEvent(uint opcode, WaylandArgument* arguments)
    {
        if (opcode == (uint)WlSurfaceEvent.Enter)
        {
            if (!_outputs.Contains(arguments[0].Pointer))
            {
                _outputs.Add(arguments[0].Pointer);
            }

            OutputsChanged();
        }
        else if (opcode == (uint)WlSurfaceEvent.Leave)
        {
            _outputs.Remove(arguments[0].Pointer);
            OutputsChanged();
        }
        else if (opcode == (uint)WlSurfaceEvent.PreferredBufferScale)
        {
            _preferredWholeScale = arguments[0].Signed;
            OutputsChanged();
        }
    }

    internal void OutputsChanged()
    {
        float scale = 1;
        if (_fractionalScale > 0)
        {
            scale = _fractionalScale;
        }
        else if (_surface.Version >= 3 || _viewport.IsBound)
        {
            if (_preferredWholeScale > 0)
            {
                scale = _preferredWholeScale;
            }
            else
            {
                foreach (nint output in _outputs)
                {
                    if (_globals.OutputScales.TryGetValue(output, out int outputScale))
                    {
                        scale = Math.Max(scale, outputScale);
                    }
                }
            }
        }

        if (Scale != scale)
        {
            Scale = scale;
            _events.ScaleChanged();
        }
    }

    internal void ApplyGeometry(Size logicalSize)
    {
        WaylandArgument scale = default;
        scale.Signed = _viewport.IsBound ? 1 : (int)Scale;
        if (_surface.Version >= 3)
        {
            _surface.Send((uint)WlSurfaceRequest.SetBufferScale, new ReadOnlySpan<WaylandArgument>(&scale, 1));
        }

        if (_viewport.IsBound)
        {
            Span<WaylandArgument> destination = stackalloc WaylandArgument[2];
            destination[0].Signed = logicalSize.Width;
            destination[1].Signed = logicalSize.Height;
            _viewport.Send((uint)WpViewportRequest.SetDestination, destination);
        }
    }

    public void OnWaylandEvent(WaylandProxy proxy, uint opcode, WaylandArgument* arguments)
    {
        if (ReferenceEquals(proxy, _fractional) && opcode == (uint)WpFractionalScaleV1Event.PreferredScale)
        {
            _fractionalScale = arguments[0].Unsigned / 120f;
            OutputsChanged();
        }
    }

    public void Dispose()
    {
        _fractional.Destroy((uint)WpFractionalScaleV1Request.Destroy);
        _viewport.Destroy((uint)WpViewportRequest.Destroy);
        _fractional.Dispose();
        _viewport.Dispose();
    }
}
