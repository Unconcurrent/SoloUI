using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandPlatform
{
    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        WaylandSurfaceAdapter surface, WaylandInputSurface input,
        DragData data, DragEffects allowed, InputOrigin origin)
    {
        if (FindOriginSeat(surface, origin, WaylandInputAuthority.Drag, out uint serial)?.DataDevice is { } device)
        {
            return device.StartDrag(surface, input, serial, origin, data, allowed);
        }

        return new(new PlatformException("Wayland has no live drag authority on this seat and surface."));
    }

    internal void AcceptDrag(WaylandSurfaceAdapter surface, DragSessionId session, DragEffects effect)
    {
        foreach (var seat in Desktop.Seats)
        {
            seat.DataDevice?.AcceptDrag(surface.InputHandle, session, effect);
        }
    }

    internal void CompleteDrop(WaylandSurfaceAdapter surface, DragSessionId session, bool accept)
    {
        foreach (var seat in Desktop.Seats)
        {
            seat.DataDevice?.CompleteDrop(surface.InputHandle, session, accept);
        }
    }
}
