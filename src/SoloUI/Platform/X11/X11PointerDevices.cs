using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11PointerDevices(X11Connection connection, X11Atoms atoms)
{
    private readonly Dictionary<ushort, Device> _devices = [];

    internal PointerDeviceKind Kind(ushort source) =>
        _devices.TryGetValue(source, out var device) ? device.Kind : PointerDeviceKind.Unknown;

    internal bool IsDirectTouch(ushort source) => _devices.TryGetValue(source, out var device) && device.DirectTouch;

    internal void Refresh()
    {
        _devices.Clear();
        var kinds = ReadTypes();
        var request = X11GrabNative.Query(connection.Handle, 0);
        nint reply = X11GrabNative.QueryReply(connection.Handle, request, out nint error);
        try
        {
            if (error != 0 || reply == 0) { return; }
            var devices = X11GrabNative.Devices(reply);
            byte* end = (byte*)reply + 32 + ((uint*)reply)[1] * 4L;
            while (devices.Remaining > 0 && devices.Data != 0 && (byte*)devices.Data <= end - 12)
            {
                ReadDevice(devices.Data, end, kinds, request.Sequence);
                X11GrabNative.NextDevice(ref devices);
            }
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    private Dictionary<ushort, uint> ReadTypes()
    {
        var result = new Dictionary<ushort, uint>();
        nint reply = X11GrabNative.ListDevicesReply(connection.Handle, X11GrabNative.ListDevices(connection.Handle), out nint error);
        try
        {
            if (reply == 0 || error != 0) { return result; }
            var devices = X11GrabNative.LegacyDevices(reply);
            byte* end = (byte*)reply + 32 + ((uint*)reply)[1] * 4L;
            while (devices.Remaining > 0 && devices.Data != 0 && (byte*)devices.Data <= end - 8)
            {
                byte* info = (byte*)devices.Data;
                result[info[4]] = *(uint*)info;
                X11GrabNative.NextLegacyDevice(ref devices);
            }
            return result;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    private void ReadDevice(nint pointer, byte* end, Dictionary<ushort, uint> kinds, uint sequence)
    {
        byte* info = (byte*)pointer;
        ushort id = *(ushort*)info;
        if (info[10] == 0 || *(ushort*)(info + 2) is not (3 or 5)) { return; }
        int nameLength = *(ushort*)(info + 8);
        if (nameLength > end - info - 12) { return; }
        var name = new ReadOnlySpan<byte>(info + 12, nameLength);
        var kind = X11ScrollValues.Classify(name, kinds.GetValueOrDefault(id), atoms["MOUSE"], atoms["TOUCHPAD"]);
        var device = new Device(kind);
        var classes = X11GrabNative.DeviceClasses(pointer);
        byte* current = (byte*)classes.Data;
        for (int index = 0; index < classes.Remaining && ClassLength(current, end) is > 0 and var length; index++)
        {
            if (*(ushort*)current == 8 && *(ushort*)(current + 4) == id && current[6] == 1)
            {
                device.DirectTouch = true;
            }
            if (*(ushort*)current == 3 && length >= 24 && *(ushort*)(current + 4) == id)
            {
                double increment = X11ScrollAxis.Fixed(*(int*)(current + 16), *(uint*)(current + 20));
                if (increment != 0)
                {
                    var axis = new X11ScrollAxis(*(ushort*)(current + 6), increment, (*(uint*)(current + 12) & 2) != 0);
                    device.Add(*(ushort*)(current + 8), axis);
                }
            }
            current += length;
        }
        SeedDevice(pointer, end, id, device, sequence);
        _devices[id] = device;
    }

    private static int ClassLength(byte* current, byte* end)
    {
        if (current == null || current > end - 8) { return 0; }
        int length = *(ushort*)(current + 2) * 4;
        return length >= 8 && length <= end - current ? length : 0;
    }

    private static void SeedDevice(nint pointer, byte* end, ushort id, Device device, uint sequence)
    {
        var classes = X11GrabNative.DeviceClasses(pointer);
        byte* current = (byte*)classes.Data;
        for (int index = 0; index < classes.Remaining && ClassLength(current, end) is > 0 and var length; index++)
        {
            if (*(ushort*)current == 2 && length >= 44 && *(ushort*)(current + 4) == id)
            {
                ushort number = *(ushort*)(current + 6);
                double value = X11ScrollAxis.Fixed(*(int*)(current + 28), *(uint*)(current + 32));
                device.Seed(number, value, sequence);
            }
            current += length;
        }
    }

    internal void Reenter(ushort source)
    {
        if (!_devices.TryGetValue(source, out var device) || device.Horizontal is null && device.Vertical is null) { return; }
        Reset(source);
        var request = X11GrabNative.Query(connection.Handle, source);
        nint reply = X11GrabNative.QueryReply(connection.Handle, request, out nint error);
        try
        {
            if (error != 0 || reply == 0) { return; }
            var devices = X11GrabNative.Devices(reply);
            byte* end = (byte*)reply + 32 + ((uint*)reply)[1] * 4L;
            byte* info = (byte*)devices.Data;
            if (devices.Remaining == 1 && info != null && info <= end - 12 &&
                *(ushort*)info == source && *(ushort*)(info + 8) <= end - info - 12)
            {
                SeedDevice(devices.Data, end, source, device, request.Sequence);
            }
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal void Reset(ushort source)
    {
        if (_devices.TryGetValue(source, out var device))
        {
            device.Horizontal?.Reset();
            device.Vertical?.Reset();
        }
    }

    internal bool SuppressLegacy(ushort source, uint button, uint flags, uint time)
    {
        if ((flags & (1 << 16)) == 0 || !_devices.TryGetValue(source, out var device)) { return false; }
        var axis = button is 4 or 5 ? device.Vertical : device.Horizontal;
        return axis?.SuppressesLegacy(time) == true;
    }

    internal (float X, float Y) Motion(ushort source, ReadOnlySpan<byte> tail, int buttonWords, int valuatorWords,
        uint sequence, uint time)
    {
        if (!_devices.TryGetValue(source, out var device)) { return default; }
        return X11ScrollValues.Read(tail, buttonWords, valuatorWords, device.Horizontal, device.Vertical, sequence, time);
    }

    private sealed class Device(PointerDeviceKind kind)
    {
        internal PointerDeviceKind Kind { get; } = kind;
        internal bool DirectTouch { get; set; }
        internal X11ScrollAxis? Horizontal { get; private set; }
        internal X11ScrollAxis? Vertical { get; private set; }

        internal void Seed(ushort number, double value, uint sequence)
        {
            if (Horizontal is { } horizontal && horizontal.Number == number) { horizontal.Seed(value, sequence); }
            if (Vertical is { } vertical && vertical.Number == number) { vertical.Seed(value, sequence); }
        }

        internal void Add(ushort direction, X11ScrollAxis axis)
        {
            if (direction == 1 && (Vertical is null || axis.Preferred && !Vertical.Preferred)) { Vertical = axis; }
            if (direction == 2 && (Horizontal is null || axis.Preferred && !Horizontal.Preferred)) { Horizontal = axis; }
        }
    }
}
