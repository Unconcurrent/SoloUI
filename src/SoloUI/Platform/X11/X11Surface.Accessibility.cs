using System.Drawing;

namespace SoloUI.Platform.X11;

internal abstract partial class X11Surface
{
    WindowHost? Linux.ILinuxAccessibilitySurface.AccessibilityHost => Events as WindowHost;
    float Linux.ILinuxAccessibilitySurface.AccessibilityScale => Configuration.Scale;
    bool Linux.ILinuxAccessibilitySurface.AccessibilityRetired => IsDisposed;

    (double X, double Y)? Linux.ILinuxAccessibilitySurface.AccessibilityScreenPoint(PointF logical)
    {
        if (IsDisposed || !Mapped) { return null; }
        var connection = Platform.Desktop.Connection;
        var result = X11Coordinates.Translate(connection, Window, connection.Screen.Root,
            Point.Empty);
        // Translate the real native client origin. Virtual-record offsets need not fit X11's signed 16-bit request fields.
        return result.IsSuccess
            ? (result.Value.X + logical.X * (double)Configuration.Scale, result.Value.Y + logical.Y * (double)Configuration.Scale) : null;
    }

    async ValueTask<bool> Linux.ILinuxAccessibilitySurface.InvokeAccessibilityAsync(Control recipient, Func<ValueTask<bool>> action)
    {
        if (Events is not WindowHost { IsRetiring: false } host || recipient.Surface?.Host != host ||
            !host.Root.Router.CanBeginNativeAction(recipient)) { return false; }
        // AT-SPI supplies no native XI2 device pair. The semantic token grants no popup or pointer/key authority.
        var origin = Platform.Origins.Add(this, 0, 0, default, 0, X11InputAuthority.None);
        try { return await host.Application.RouteNativeAction(host, origin, action); }
        finally
        {
            host.Root.Router.ExpireNativeAction(origin);
            Platform.Origins.Forget(origin);
        }
    }
}
