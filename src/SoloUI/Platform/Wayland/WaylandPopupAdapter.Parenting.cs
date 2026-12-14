using System.Drawing;

namespace SoloUI.Platform.Wayland;

internal sealed partial class WaylandPopupAdapter
{
    // Keep the logical owner for input authority and lifetime. Only the native
    // xdg role skips non-grabbing ancestors, which cannot parent a native grab.
    private static WaylandSurfaceAdapter ResolveNativeParent(WaylandSurfaceAdapter logicalParent,
        bool grabbing, out PointF offset)
    {
        offset = PointF.Empty;
        var current = logicalParent;
        while (grabbing && current is WaylandPopupAdapter popup && !popup._placement.GrabsInput)
        {
            offset.X += popup._logicalBounds.X;
            offset.Y += popup._logicalBounds.Y;
            current = popup._parent;
        }

        return current;
    }

    private static PopupPlacement Translate(in PopupPlacement placement, PointF offset)
    {
        var anchor = placement.Anchor;
        anchor.Offset(offset);
        return placement with { Anchor = anchor };
    }

    private RectangleF PlacementFromNative(RectangleF bounds)
    {
        bounds.Offset(-_nativeOffset.X, -_nativeOffset.Y);
        bool changed = _hasPlacement && _logicalBounds != bounds;
        _logicalBounds = bounds;
        _hasPlacement = true;
        if (Input is { } input) { input.PopupPositionInParent = bounds.Location; }
        if (changed)
        {
            Platform.PopupParentChanged(this);
        }

        return bounds;
    }

    internal bool IsLogicalDescendantOf(WaylandSurfaceAdapter ancestor)
    {
        var current = _parent;
        while (true)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            if (current is not WaylandPopupAdapter popup)
            {
                return false;
            }

            current = popup._parent;
        }
    }

    internal bool TranslatesThrough(WaylandPopupAdapter ancestor)
    {
        var current = _parent;
        while (!ReferenceEquals(current, _nativeParent) && current is WaylandPopupAdapter popup)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = popup._parent;
        }

        return false;
    }

    internal void DismissForParentChange()
    {
        if (!IsDisposed && !_parentChanged)
        {
            // The confirmed offset is no longer authoritative. End this native
            // role and its topmost stack before another frame can show it at an
            // obsolete anchor; the next Wait delivers ordinary Dismissed.
            Platform.RecreatePopup(this);
            _parentChanged = true;
        }
    }
}
