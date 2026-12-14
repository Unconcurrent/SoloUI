using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal static unsafe class X11DeviceGrabs
{
    internal static Result<X11DevicePair, PlatformException> Pair(X11Connection connection, ushort device)
    {
        nint reply = X11GrabNative.QueryReply(connection.Handle, X11GrabNative.Query(connection.Handle, device), out nint error);
        try
        {
            if (error != 0) { return new(X11Connection.ProtocolFailure(error)); }
            if (reply != 0)
            {
                var devices = X11GrabNative.Devices(reply);
                if (devices.Remaining == 1 && devices.Data != 0)
                {
                    var info = (ushort*)devices.Data;
                    if (info[0] == device && info[2] != 0 && ((byte*)info)[10] != 0)
                    {
                        if (info[1] == 1) { return new(new X11DevicePair(device, info[2])); }
                        if (info[1] == 2) { return new(new X11DevicePair(info[2], device)); }
                    }
                }
            }
            return new(new PlatformException("The X11 input route has no live master device pair."));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal static Result<PlatformException> Grab(X11Connection connection, uint window, uint timestamp,
        ushort device, bool ownerEvents, uint mask, uint cursor = 0)
    {
        var cookie = X11GrabNative.Grab(connection.Handle, window, timestamp, cursor, device, 1, 1,
            ownerEvents ? (byte)1 : (byte)0, 1, &mask);
        nint reply = X11GrabNative.GrabReply(connection.Handle, cookie, out nint error);
        try
        {
            if (error != 0) { return new(X11Connection.ProtocolFailure(error)); }
            return reply != 0 && ((byte*)reply)[8] == 0
                ? default : new(new PlatformException("The X11 server refused the device grab."));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal static Result<PlatformException> Release(X11Connection connection, ushort device) =>
        connection.Check(XcbExtensions.UngrabInput(connection.Handle, 0, device));

    internal static Result<PlatformException> AcceptTouch(X11Connection connection, ushort device, uint touchId, uint grabWindow) =>
        connection.Check(X11GrabNative.AllowEvents(connection.Handle, 0, device, 6, touchId, grabWindow));
}

internal readonly record struct X11DevicePair(ushort Pointer, ushort Keyboard);
