using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed partial class AtSpiNode(LinuxAccessibility server, ILinuxAccessibilitySurface surface, WindowHost host,
    Control control, LinuxAccessibility.NodeIdentity identity, string path)
{
    internal LinuxAccessibility Server => server;
    internal ILinuxAccessibilitySurface Surface => surface;
    internal WindowHost Host => host;
    internal Control Control => control;
    internal LinuxAccessibility.NodeIdentity Identity => identity;
    internal string Path => path;
    internal long? Key => identity.Key;
    internal bool Retired { get; set; }
    internal int Consumers { get; set; }
    internal bool IsWindow => Key is null && ReferenceEquals(control, host.Root.Root);

    internal ControlDescription Describe()
    {
        host.Application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(Retired || surface.AccessibilityRetired || host.IsRetiring ||
            control.IsDisposingOrDisposed || control.Attachment != identity.Attachment || control.Surface?.Host != host, this);
        var description = control.Describe();
        if (Key is not { } key) { return description; }
        var records = description.Records;
        ObjectDisposedException.ThrowIf(records is null || records.Version != identity.Version ||
            !server.MatchesSource(records.SourceIdentity, identity.Source) || records.IndexOfKey(key) < 0, this);
        return records is null ? throw new InvalidOperationException("The indexed source has retired.") : records.Describe(key);
    }

    internal Rectangle Bounds(uint coordinates)
    {
        var bounds = Describe().Bounds;
        float scale = surface.AccessibilityScale;
        (double X, double Y) point;
        if (coordinates == 0)
        {
            point = surface.AccessibilityScreenPoint(bounds.Location) ?? throw new NotSupportedException(
                "This native surface does not provide authoritative screen coordinates. Use window coordinates.");
        }
        else if (coordinates is 1 or 2)
        {
            var origin = coordinates == 2 && Parent() is { } parent ? parent.Describe().Bounds.Location : PointF.Empty;
            point = ((bounds.X - origin.X) * (double)scale, (bounds.Y - origin.Y) * (double)scale);
        }
        else { throw new ArgumentOutOfRangeException(nameof(coordinates)); }
        return PhysicalBounds(bounds, point, scale);
    }

    private Rectangle? ScreenBounds(ControlDescription description) =>
        surface.AccessibilityScreenPoint(description.Bounds.Location) is { } point
            ? PhysicalBounds(description.Bounds, point, surface.AccessibilityScale) : null;

    private static Rectangle PhysicalBounds(RectangleF bounds, (double X, double Y) point, float scale) =>
        Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(point.X, 1), LayoutRounding.PhysicalEdge(point.Y, 1),
            LayoutRounding.PhysicalEdge(point.X + bounds.Width * (double)scale, 1),
            LayoutRounding.PhysicalEdge(point.Y + bounds.Height * (double)scale, 1));

    internal async ValueTask<bool> ActionAsync(ControlAction action, string? value = null)
    {
        var description = Describe();
        if (!control.CanPerformDescriptionAction(action, description.Actions)) { return false; }
        return await surface.InvokeAccessibilityAsync(control, () => Key is { } key && control.Describe().Records is { } records
            ? records.PerformActionAsync(key, action, value) : control.PerformDescriptionActionAsync(action, value));
    }
}
