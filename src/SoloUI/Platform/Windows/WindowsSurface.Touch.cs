using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface
{
    private Dictionary<uint, TouchKey>? _touchIds;

    private bool HandleTouch(uint message, nuint parameter)
    {
        uint id = (ushort)parameter;
        TouchKey key = default;
        bool tracking = _touchIds?.TryGetValue(id, out key) == true;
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
            key = new TouchKey(info.SourceDevice, id);
            (_touchIds ??= [])[id] = key;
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
        Events.Touch(new TouchInput(kind, key, LogicalPoint(info.Pixel), Platform.InputTimestamp, origin, ScreenPixel: screen));
        return true;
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
