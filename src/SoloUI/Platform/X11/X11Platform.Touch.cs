using System.Drawing;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Platform
{
    private Dictionary<TouchKey, X11Surface>? _touches;

    private void DispatchTouch(byte* data, ushort kind)
    {
        ushort source = *(ushort*)(data + 56);
        if (Desktop.PointerDevices?.IsDirectTouch(source) != true) { return; }
        var key = new TouchKey(source, *(uint*)(data + 16));
        ushort device = *(ushort*)(data + 10);
        uint time = *(uint*)(data + 12);
        uint eventWindow = *(uint*)(data + 24);
        PointF root = new(*(int*)(data + 36) / 65536f, *(int*)(data + 40) / 65536f);
        var input = kind == 18 ? TouchInputKind.Down : kind == 19 ? TouchInputKind.Move : TouchInputKind.Up;
        X11Surface? surface;
        if (input == TouchInputKind.Down)
        {
            if (_touches?.ContainsKey(key) == true) { return; }
            if (_popupGrab is { } grab && device == grab.Devices.Pointer && eventWindow == grab.Root.Window)
            {
                // Ownership may follow Begin. Latch the showing before another contact can change the popup chain.
                var hit = grab.Dismissing ? null : PopupUnder(grab.Root, root, FindSurface(*(uint*)(data + 28)));
                grab.PendingTouches.TryAdd(key, new(hit, root, time));
                return;
            }
            surface = FindSurface(eventWindow);
            if (surface is not { Mapped: true, IsDisposed: false }) { return; }
        }
        else
        {
            if (_popupGrab is { } grab && grab.PendingTouches.TryGetValue(key, out var pending))
            {
                if (input == TouchInputKind.Up) { grab.PendingTouches.Remove(key); }
                else { grab.PendingTouches[key] = pending with { Latest = new(root, time) }; }
                return;
            }
            surface = _touches?.GetValueOrDefault(key);
            if (surface is not { Mapped: true, IsDisposed: false }) { return; }
            if (input == TouchInputKind.Up) { _touches?.Remove(key); }
        }

        if (surface is X11Popup popup && !popup.TakesPointerIn(popup)) { return; }
        if (!TryTouchPosition(surface, eventWindow, root, data, out var position))
        {
            _touches?.Remove(key);
            DeliverTouch(surface, TouchInputKind.Cancel, key, device, time, root, default);
            return;
        }
        DeliverTouch(surface, input, key, device, time, root, position);
    }

    private bool TryTouchPosition(X11Surface surface, uint eventWindow, PointF root, byte* data, out PointF position)
    {
        float scale = surface.Configuration.Scale;
        if (eventWindow == surface.Window)
        {
            float unit = 65536f * scale;
            position = new(*(int*)(data + 44) / unit, *(int*)(data + 48) / unit);
            return true;
        }
        if (surface is X11Popup showing)
        {
            position = PopupTouchPosition(showing, root);
            return true;
        }
        var connection = Desktop.Connection;
        var translated = X11Coordinates.Translate(connection, surface.Window, connection.Screen.Root, Point.Empty);
        position = translated.IsSuccess
            ? new((root.X - translated.Value.X) / scale, (root.Y - translated.Value.Y) / scale) : default;
        return translated.IsSuccess;
    }

    private void DispatchTouchOwnership(byte* data)
    {
        ushort device = *(ushort*)(data + 10);
        if (_popupGrab is not { } grab || device != grab.Devices.Pointer || *(uint*)(data + 24) != grab.Root.Window) { return; }
        var key = new TouchKey(*(ushort*)(data + 36), *(uint*)(data + 16));
        if (!grab.PendingTouches.Remove(key, out var down)) { return; }
        if (!X11DeviceGrabs.AcceptTouch(Desktop.Connection, device, (uint)key.Id, grab.Root.Window).IsSuccess || grab.Dismissing)
        {
            return;
        }
        if (down.Target is not { } popup)
        {
            grab.Dismissing = true;
            grab.Root.Dismiss();
        }
        else if (popup.TakesPointerIn(grab.Root))
        {
            DeliverPopupTouch(popup, TouchInputKind.Down, key, device, new(down.RootPosition, down.Time));
            if (down.Latest is { } latest && popup.TakesPointerIn(grab.Root) && _touches?.ContainsKey(key) == true)
            {
                DeliverPopupTouch(popup, TouchInputKind.Move, key, device, latest);
            }
        }
    }

    private void DeliverPopupTouch(X11Popup popup, TouchInputKind kind, TouchKey key, ushort device, PopupTouchPoint point) =>
        DeliverTouch(popup, kind, key, device, point.Time, point.Root, PopupTouchPosition(popup, point.Root));

    private void DeliverTouch(X11Surface surface, TouchInputKind input, TouchKey key, ushort device, uint time, PointF root,
        PointF position)
    {
        if (input == TouchInputKind.Down) { (_touches ??= [])[key] = surface; }
        var origin = input == TouchInputKind.Down
            ? Origins.Add(surface, device, time, root, 0, X11InputAuthority.Popup | X11InputAuthority.Activation)
            : InputOrigin.None;
        surface.Events.Touch(new(input, key, position, Desktop.Clock.Timestamp(time), origin, ScreenPixel: Point.Round(root)));
        RecordEvent();
    }

    private void RetireRemovedTouchDevices()
    {
        if (_popupGrab is { PendingTouches.Count: > 0 } grab)
        {
            foreach (var key in grab.PendingTouches.Keys.ToArray())
            {
                if (Desktop.PointerDevices?.IsDirectTouch((ushort)key.Device) != true) { grab.PendingTouches.Remove(key); }
            }
        }
        if (_touches is not { Count: > 0 } contacts) { return; }
        foreach (var (key, surface) in contacts.ToArray())
        {
            if (Desktop.PointerDevices?.IsDirectTouch((ushort)key.Device) == true) { continue; }
            contacts.Remove(key);
            surface.Events.Touch(new(TouchInputKind.Cancel, key, default, Time.GetTimestamp(), default));
            RecordEvent();
        }
    }

    private void ForgetTouch(X11Surface surface)
    {
        if (_touches is not { Count: > 0 } contacts) { return; }
        foreach (var (key, owner) in contacts.ToArray())
        {
            if (owner == surface) { contacts.Remove(key); }
        }
    }

    private void ConsumePendingPopupTouches(X11PopupGrab grab)
    {
        // Closing the showing must not replay a Begin already assigned to it through the grab.
        foreach (var key in grab.PendingTouches.Keys)
        {
            _ = X11DeviceGrabs.AcceptTouch(Desktop.Connection, grab.Devices.Pointer, (uint)key.Id, grab.Root.Window);
        }
        grab.PendingTouches.Clear();
    }

    private static PointF PopupTouchPosition(X11Popup popup, PointF root)
    {
        float scale = popup.Configuration.Scale;
        return new((root.X - popup.Bounds.X) / scale, (root.Y - popup.Bounds.Y) / scale);
    }

    private readonly record struct PendingPopupTouch(X11Popup? Target, PointF RootPosition, uint Time, PopupTouchPoint? Latest = null);
    private readonly record struct PopupTouchPoint(PointF Root, uint Time);
}
