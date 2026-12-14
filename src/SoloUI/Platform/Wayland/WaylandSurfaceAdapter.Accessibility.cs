using System.Drawing;

namespace SoloUI.Platform.Wayland;

internal abstract partial class WaylandSurfaceAdapter
{
    WindowHost? Linux.ILinuxAccessibilitySurface.AccessibilityHost => Events.ToolboxHost;
    float Linux.ILinuxAccessibilitySurface.AccessibilityScale => Scale;
    bool Linux.ILinuxAccessibilitySurface.AccessibilityRetired => IsDisposed;

    // xdg-shell supplies no authoritative global position for this surface.
    (double X, double Y)? Linux.ILinuxAccessibilitySurface.AccessibilityScreenPoint(PointF logical) => null;

    async ValueTask<bool> Linux.ILinuxAccessibilitySurface.InvokeAccessibilityAsync(Control recipient, Func<ValueTask<bool>> action)
    {
        if (Events.ToolboxHost is not { IsRetiring: false } host || recipient.Surface?.Host != host ||
            !host.Root.Router.CanBeginNativeAction(recipient)) { return false; }
        // A native semantic route has no seat event or compositor serial. Its token grants no native gesture authority.
        var origin = Platform.Desktop.Origins.Add(InputHandle, 0, 0, WaylandInputAuthority.None);
        try { return await host.Application.RouteNativeAction(host, origin, action); }
        finally
        {
            host.Root.Router.ExpireNativeAction(origin);
            Platform.Desktop.Origins.Forget(origin);
        }
    }
}
