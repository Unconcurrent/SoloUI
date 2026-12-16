using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private Dictionary<uint, (TouchKey Key, InputOrigin Origin)>? _touchIds;

    private bool HandleTouch(uint message, nuint parameter)
    {
        uint id = (ushort)parameter;
        if (Platform.CarriesTouch(this, id))
        {
            CarryTouchDrag(message, id);
            return true;
        }
        TouchKey key = default;
        bool tracking = false;
        if (_touchIds is { } known && known.TryGetValue(id, out var contact))
        {
            tracking = true;
            key = contact.Key;
        }
        if (!tracking && (Win32.GetPointerType(id, out uint type) == 0 || type != 2)) { return false; }

        // Touch has no hover path. The HWND owns the implicit contact capture until up or capture loss.
        if (message is 0x0249 or 0x024a) { return true; }
        if (message == 0x024c)
        {
            CancelTouch(id, key);
            return true;
        }
        if (Win32.GetPointerInfo(id, out var info) == 0 || (info.Flags & 0x8000) != 0)
        {
            CancelTouch(id, key);
            return true;
        }
        var screen = new System.Drawing.Point(info.Pixel.X, info.Pixel.Y);
        if (Win32.ScreenToClient(Handle, ref info.Pixel) == 0)
        {
            CancelTouch(id, key);
            return true;
        }

        TouchInputKind kind;
        if (message == 0x0246)
        {
            // A second finger cancels a drag that a held finger is carrying.
            _ = Platform.CancelTouchDrag();
            key = new TouchKey(info.SourceDevice, id);
            kind = TouchInputKind.Down;
        }
        else if (!tracking) { return true; }
        else if (message == 0x0247)
        {
            _touchIds?.Remove(id);
            kind = TouchInputKind.Up;
        }
        else if (message == 0x0245) { kind = TouchInputKind.Move; }
        else { return true; }

        var origin = kind == TouchInputKind.Down ? Platform.RecordOrigin(this) : InputOrigin.None;
        if (kind == TouchInputKind.Down) { (_touchIds ??= [])[id] = (key, origin); }
        Events.Touch(new TouchInput(kind, key, LogicalPoint(info.Pixel), Platform.InputTimestamp, origin, ScreenPixel: screen));
        return true;
    }

    // The contact that began a drag moves it, drops it where it lifts and cancels it when the system takes it away.
    private void CarryTouchDrag(uint message, uint id)
    {
        if (message is 0x0249 or 0x024a) { return; }
        if (message is not (0x0245 or 0x0247) || Win32.GetPointerInfo(id, out var info) == 0 || (info.Flags & 0x8000) != 0)
        {
            _ = Platform.CancelTouchDrag();
            return;
        }
        Platform.RouteTouchDrag(this, info.Pixel, release: message == 0x0247);
    }

    internal void ReceiveTouchDrag(in DragInput input) => Events.Drag(input);

    // The contact stops being a touch of this window and carries the drag from here on.
    private Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartTouchDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin)
    {
        foreach (var (id, contact) in _touchIds ?? [])
        {
            if (contact.Origin != origin) { continue; }
            var started = Platform.StartTouchDrag(this, id, data, allowedEffects, origin);
            if (started.IsSuccess) { _touchIds?.Remove(id); }
            return started;
        }
        return new(new PlatformException("The drag needs a held mouse button or a finger still on the window."));
    }

    private void CancelTouch(uint id, TouchKey key)
    {
        if (_touchIds?.Remove(id) == true)
        {
            Events.Touch(new TouchInput(TouchInputKind.Cancel, key, default, Platform.InputTimestamp, InputOrigin.None));
        }
    }
}

internal static unsafe partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct PointerInfo
    {
        internal uint Type, Id, FrameId, Flags;
        internal nint SourceDevice, Window;
        internal Point Pixel, Himetric, PixelRaw, HimetricRaw;
        internal uint Time, HistoryCount;
        internal int InputData;
        internal uint KeyStates;
        internal ulong PerformanceCount;
        internal uint ButtonChange;
    }

    [LibraryImport("user32.dll")]
    internal static partial int GetPointerType(uint id, out uint type);

    [LibraryImport("user32.dll")]
    internal static partial int GetPointerInfo(uint id, out PointerInfo info);
}
