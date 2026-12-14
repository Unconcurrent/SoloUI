using System.Drawing;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Platform
{
    private X11PopupGrab? _popupGrab;

    internal bool HasPopupGrab => _popupGrab is not null;

    public Result<IPlatformPopup, PlatformException> CreatePopup(IPlatformSurface owner, in PopupPlacement placement,
        InputOrigin origin, ISurfaceEvents events)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (owner is not X11Surface { Mapped: true, IsDisposed: false } surface || !ReferenceEquals(surface.Platform, this))
        {
            return new(new PlatformException("The X11 popup owner is not a live showing on this display."));
        }

        X11Origin? issuedOrigin = null;
        if (placement.GrabsInput)
        {
            if (!Origins.TryGet(surface, origin, X11InputAuthority.Popup, out var press))
            {
                return new(new PlatformException("The exact X11 popup origin has retired."));
            }
            if (surface is X11Popup { GrabsInput: true } parent)
            {
                if (_popupGrab is not { Dismissing: false } grab || !ReferenceEquals(grab.Root, parent.RootPopup))
                {
                    return new(new PlatformException("The X11 grabbing popup chain has retired."));
                }
            }
            else if (_popupGrab is not null)
            {
                return new(new PlatformException("The display already has an active X11 popup grab."));
            }
            issuedOrigin = press;
        }

        return X11Popup.Create(this, surface, placement, issuedOrigin, events);
    }

    internal Result<PlatformException> BeginPopupGrab(X11Popup popup, X11Origin origin)
    {
        var connection = Desktop.Connection;
        var pair = X11DeviceGrabs.Pair(connection, origin.Device);
        if (!pair.IsSuccess) { return new(pair.Error); }
        uint pointerMask = (1u << 4) | (1u << 5) | (1u << 6) | (1u << 7) | (1u << 8);
        if (connection.DirectTouchAvailable) { pointerMask |= (1u << 18) | (1u << 19) | (1u << 20) | (1u << 21); }
        var pointer = X11DeviceGrabs.Grab(connection, popup.Window, origin.Timestamp, pair.Value.Pointer,
            ownerEvents: true, pointerMask);
        if (!pointer.IsSuccess) { return pointer; }

        bool transferred = false;
        try
        {
            const uint keys = (1 << 2) | (1 << 3);
            var keyboard = X11DeviceGrabs.Grab(connection, popup.Window, origin.Timestamp, pair.Value.Keyboard,
                ownerEvents: false, keys);
            if (!keyboard.IsSuccess) { return keyboard; }
            _popupGrab = new(popup, pair.Value);
            UpdateInputMethodTarget();
            transferred = true;
            return default;
        }
        finally
        {
            if (!transferred) { _ = X11DeviceGrabs.Release(connection, pair.Value.Pointer); }
        }
    }

    internal void TrackPopupPress(X11Popup popup, X11Origin origin)
    {
        if (_popupGrab is { } grab && origin.Device == grab.Devices.Pointer)
        {
            grab.Openings[origin.Button] = (popup, origin);
        }
    }

    internal void EndPopupGrab(X11Popup popup)
    {
        if (_popupGrab is not { } grab) { return; }

        RetirePopupPress(grab, popup);
        if (ReferenceEquals(grab.Root, popup))
        {
            ConsumePendingPopupTouches(grab);
            _popupGrab = null;
            UpdateInputMethodTarget();
            var connection = Desktop.Connection;
            _ = X11DeviceGrabs.Release(connection, grab.Devices.Keyboard);
            _ = X11DeviceGrabs.Release(connection, grab.Devices.Pointer);
        }
    }

    private void RetirePopupPress(X11PopupGrab grab, X11Popup popup)
    {
        foreach (var (button, opening) in grab.Openings)
        {
            if (opening.Popup != popup) { continue; }
            grab.Openings.Remove(button);
            var press = opening.Press;
            if (press.Surface is X11Surface { IsDisposed: false } owner &&
                Origins.TryGet(owner, new InputOrigin(press.Token), X11InputAuthority.Popup, out var current) &&
                current.Held && RetireDragPress(current))
            {
                if (grab.Root == popup)
                {
                    owner.Events.PointerCaptureLost();
                }
                else
                {
                    owner.Events.PointerPressRetired(new InputOrigin(press.Token), TranslateButton(button),
                        HasHeldPointerPress(owner, grab.Devices.Pointer));
                }
            }
            return;
        }
    }

    private X11Popup? PopupUnder(X11Popup root, PointF position, X11Surface? eventSurface)
    {
        var point = new Point(LayoutRounding.RoundPhysical(position.X), LayoutRounding.RoundPhysical(position.Y));
        X11Popup? result = null;
        foreach (var candidate in _surfaces.Values)
        {
            // XI2 may deliver to the grab window. Use root geometry, preferring the native recipient among peers.
            if (candidate is X11Popup popup && popup.Bounds.Contains(point) && popup.TakesPointerIn(root) &&
                (result is null || popup.Depth > result.Depth ||
                    (popup.Depth == result.Depth && !ReferenceEquals(result, eventSurface))))
            {
                result = popup;
            }
        }
        return result;
    }

    private X11Popup TopPopup(X11Popup root)
    {
        X11Popup result = root;
        foreach (var candidate in _surfaces.Values)
        {
            if (candidate is X11Popup { IsDisposed: false, Mapped: true, GrabsInput: true } popup &&
                ReferenceEquals(popup.RootPopup, root) && popup.Depth >= result.Depth)
            {
                result = popup;
            }
        }
        return result;
    }

    private bool RoutePopupPointer(ushort device, ushort kind, uint button, PointF position, bool wheelButton,
        ref X11Surface surface, ref PointF local, out InputOrigin continuing, out bool outsideSurface)
    {
        continuing = InputOrigin.None;
        outsideSurface = false;
        if (_popupGrab is not { } grab || grab.Devices.Pointer != device) { return true; }
        if (grab.Dismissing) { return false; }

        // A crossing-out belongs to the surface the pointer left, even when it is now over a descendant.
        if (kind == 8 && surface is X11Popup departing && departing.TakesPointerIn(grab.Root)) { return true; }
        var hit = PopupUnder(grab.Root, position, surface);
        if (kind == 5 && grab.Openings.Remove(button, out var opening) &&
            opening.Press.Surface is X11Surface { IsDisposed: false } source &&
            Origins.TryGet(source, new InputOrigin(opening.Press.Token), X11InputAuthority.Popup, out var press) && press.Held &&
            opening.Popup.TakesPointerIn(grab.Root))
        {
            continuing = new InputOrigin(press.Token);
            outsideSurface = hit is null || !hit.TakesPointerIn(opening.Popup);
            if (outsideSurface) { hit = opening.Popup; }
        }
        else if (kind == 5 && !wheelButton && _pressed.TryGetValue((device, button), out var owner) &&
            owner is { Mapped: true, IsDisposed: false } && owner != hit)
        {
            return RoutePopupOwnerRelease(device, button, position, hit, owner, ref surface, ref local, out outsideSurface);
        }
        if (hit is null)
        {
            if (kind is 6 or 7 or 8 && ReferenceEquals(surface, grab.Root.Owner)) { return true; }
            return kind == 4 && !wheelButton && RouteDownOutsideGrab(grab, surface, local);
        }

        surface = hit;
        float scale = hit.Configuration.Scale;
        local = new((position.X - hit.Bounds.X) / scale, (position.Y - hit.Bounds.Y) / scale);
        return true;
    }

    private static bool RouteDownOutsideGrab(X11PopupGrab grab, X11Surface recipient, PointF local)
    {
        // Owner-events supplies real local coordinates for this recipient. If XI2 only delivered to the grab window,
        // we have no underlying owner event to pass on and must not manufacture one.
        for (X11Surface? owner = grab.Root.Owner; owner is not null; owner = owner.Owner)
        {
            if (owner == recipient && ContainsLocalPointer(owner, local)) { return true; }
        }

        grab.Dismissing = true;
        grab.Root.Dismiss();
        return false;
    }

    private static bool ContainsLocalPointer(X11Surface surface, PointF local)
    {
        var pixels = surface.Configuration.PixelSize;
        var scale = surface.Configuration.Scale;
        return local.X >= 0 && local.Y >= 0 && local.X < pixels.Width / scale && local.Y < pixels.Height / scale;
    }

    private bool RoutePopupOwnerRelease(ushort device, uint button, PointF position, X11Popup? hit,
        X11Surface owner, ref X11Surface surface, ref PointF local, out bool outsideSurface)
    {
        // XI2 owner-events can report through the active grab window. Compute local coordinates on the press owner.
        if (owner is X11Popup popup)
        {
            local = new((position.X - popup.Bounds.X) / popup.Configuration.Scale,
                (position.Y - popup.Bounds.Y) / popup.Configuration.Scale);
            surface = popup;
            outsideSurface = hit is not null || !ContainsLocalPointer(owner, local);
            return true;
        }

        outsideSurface = hit is not null;
        if (surface != owner)
        {
            var connection = Desktop.Connection;
            var origin = X11Coordinates.Translate(connection, owner.Window, connection.Screen.Root, Point.Empty);
            if (!origin.IsSuccess)
            {
                ReleasePointerPress(device, button);
                owner.Events.PointerCaptureLost();
                return false;
            }

            float scale = owner.Configuration.Scale;
            local = new((position.X - origin.Value.X) / scale, (position.Y - origin.Value.Y) / scale);
            surface = owner;
        }

        outsideSurface |= !ContainsLocalPointer(owner, local);
        return true;
    }

    internal void OwnerMoved(X11Surface owner)
    {
        (Services as Linux.LinuxServices)?.NotifyAccessibilityGeometry(owner);
        foreach (var surface in _surfaces.Values)
        {
            if (surface is X11Popup popup && ReferenceEquals(popup.Owner, owner))
            {
                popup.OwnerMoved();
                OwnerMoved(popup);
            }
        }
    }

    private sealed class X11PopupGrab(X11Popup root, X11DevicePair devices)
    {
        internal X11Popup Root { get; } = root;
        internal X11DevicePair Devices { get; } = devices;
        internal Dictionary<uint, (X11Popup Popup, X11Origin Press)> Openings { get; } = [];
        internal Dictionary<TouchKey, PendingPopupTouch> PendingTouches { get; } = [];
        internal bool Dismissing { get; set; }
    }
}
