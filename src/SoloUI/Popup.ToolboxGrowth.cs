using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

public partial class Popup
{
    private PopupPlacement _showingPlacement;
    private ToolboxGrowth? _toolboxGrowth;
    private int _nextPlacementRevision;
    private int _placedRevision;

    internal bool AcceptsPlacementRevision(int revision) =>
        revision == (_toolboxGrowth?.Placement.Revision ?? _showingPlacement.Revision);

    internal bool HasConfirmedToolboxPlacement(WindowHost host) =>
        CurrentToolboxNative(host) is null ||
        _toolboxGrowth is null && _placed && _placedRevision == _showingPlacement.Revision &&
        host.Configuration.PlacementRevision == _placedRevision;

    private void RememberPlacement(in PopupPlacement placement)
    {
        _toolboxGrowth = null;
        _showingPlacement = placement;
    }

    internal ToolboxGrowth? BeginToolboxGrowth(WindowHost host, SizeF content) => BeginToolboxResize(host, content, null);

    internal ToolboxGrowth? BeginToolboxResize(WindowHost host, SizeF content, SizeF? expectedCurrent)
    {
        if (_toolboxGrowth is not null || CurrentToolboxNative(host) is not { } native ||
            _showingAnchorSurface is not { } parent || !HasToolboxAnchor() ||
            !host.IsConfigured || !_placed || _placedRevision != _showingPlacement.Revision ||
            host.Configuration.PlacementRevision != _placedRevision) { return null; }

        var scale = host.Configuration.Scale;
        var size = ProjectedDesiredSize(Padding.Outset(content));
        var pixels = ToPhysicalSize(size, scale);
        var previous = host.Configuration.PixelSize;
        if (pixels.Width != previous.Width || pixels.Height == previous.Height ||
            (expectedCurrent is { } current
                ? ToPhysicalSize(ProjectedDesiredSize(Padding.Outset(current)), scale) != previous
                : pixels.Height < previous.Height)) { return null; }
        var placement = _showingPlacement with { Size = size, Revision = ++_nextPlacementRevision };
        var ownerScale = parent.Scale;
        var origin = PhysicalBoundsOf(_confirmedPlacement, ownerScale).Location;
        var request = new ToolboxGrowth(host, placement, scale, ownerScale, origin, pixels);
        _toolboxGrowth = request;
        if (native.Reposition(host.NativePlacement(placement)).IsSuccess) { return request; }
        _toolboxGrowth = null;
        return null;
    }

    internal ToolboxGrowthState ReadToolboxGrowth(ToolboxGrowth request)
    {
        var host = request.Host;
        if (_toolboxGrowth != request || CurrentToolboxNative(host) is null || !HasToolboxAnchor() ||
            _showingAnchorSurface?.Scale != request.OwnerScale) { return ToolboxGrowthState.Refused; }
        if (host.Configuration.PlacementRevision != request.Placement.Revision || _placedRevision != request.Placement.Revision)
        {
            return ToolboxGrowthState.Pending;
        }
        var placed = PhysicalBoundsOf(_confirmedPlacement, request.OwnerScale);
        return host.Configuration.Scale == request.Scale && host.Configuration.PixelSize == request.Pixels &&
            placed.Location == request.Origin && placed.Size == request.Pixels ? ToolboxGrowthState.Confirmed : ToolboxGrowthState.Refused;
    }

    internal void EndToolboxGrowth(ToolboxGrowth request, bool keep)
    {
        if (_toolboxGrowth != request || CurrentToolboxNative(request.Host) is not { } native) { return; }
        if (keep)
        {
            RememberPlacement(request.Placement);
            return;
        }
        var restore = _showingPlacement with { Revision = ++_nextPlacementRevision };
        RememberPlacement(restore);
        if (!native.Reposition(request.Host.NativePlacement(restore)).IsSuccess)
        {
            Close();
        }
    }

    private IPlatformPopup? CurrentToolboxNative(WindowHost host) =>
        _root?.Host == host && !host.IsRetiring && host.Native is IPlatformPopup { ConfirmsToolboxPlacement: true } popup ? popup : null;

    private bool HasToolboxAnchor() => _showingAnchor is { } anchor && _showingAnchorSurface == anchor.Surface &&
        _showingAnchorSurface is { } surface &&
        _showingPlacement.Anchor == DisplayedAnchor(surface, new RectangleF(anchor.WindowOrigin, anchor.LocalBounds.Size));

    private static Rectangle PhysicalBoundsOf(RectangleF bounds, float scale) =>
        Rectangle.FromLTRB(LayoutRounding.PhysicalEdge(bounds.Left, scale), LayoutRounding.PhysicalEdge(bounds.Top, scale),
            LayoutRounding.PhysicalEdge(bounds.Right, scale), LayoutRounding.PhysicalEdge(bounds.Bottom, scale));

    private static Size ToPhysicalSize(SizeF size, float scale) =>
        new(LayoutRounding.PhysicalEdge(size.Width, scale), LayoutRounding.PhysicalEdge(size.Height, scale));

    internal sealed record ToolboxGrowth(
        WindowHost Host, PopupPlacement Placement, float Scale, float OwnerScale, Point Origin, Size Pixels);
    internal enum ToolboxGrowthState { Pending, Confirmed, Refused }
}
