using System.Drawing;

namespace SoloUI.Platform.Wayland;

internal sealed unsafe partial class WaylandToplevel
{
    private ClientCaptionActions _pendingCaptionActions;

    internal ClientCaptionActions CaptionActions { get; private set; }
    internal bool IsTiled { get; private set; }

    private void ReadCaptionActions(ReadOnlySpan<uint> capabilities)
    {
        var actions = ClientCaptionActions.None;
        if (capabilities.Contains(1u)) { actions |= ClientCaptionActions.Menu; }
        if (capabilities.Contains(2u)) { actions |= ClientCaptionActions.Maximize; }
        if (capabilities.Contains(4u)) { actions |= ClientCaptionActions.Minimize; }

        _pendingCaptionActions = actions;
    }

    internal void ShowWindowMenu(nint seat, uint serial, PointF position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Span<WaylandArgument> arguments = stackalloc WaylandArgument[4];
        arguments[0].Pointer = seat;
        arguments[1].Unsigned = serial;
        // xdg-shell takes whole surface-local units, independent of the buffer
        // scale. Use the shared edge rule at one unit per protocol coordinate.
        arguments[2].Signed = LayoutRounding.PhysicalEdge(position.X, 1);
        arguments[3].Signed = LayoutRounding.PhysicalEdge(position.Y, 1);
        _toplevel.Send((uint)XdgToplevelRequest.ShowWindowMenu, arguments);
    }
}
