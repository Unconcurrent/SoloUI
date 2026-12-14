using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal static unsafe class X11Extensions
{
    internal static Result<X11Extension, PlatformException> Require(X11Connection connection, string name)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        XcbCookie cookie;
        fixed (byte* pointer = bytes)
        {
            cookie = XcbNative.QueryExtension(connection.Handle, checked((ushort)bytes.Length), pointer);
        }

        nint reply = XcbNative.ExtensionReply(connection.Handle, cookie, out nint error);
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            byte* data = (byte*)reply;
            return reply == 0 || data[8] == 0
                ? new(new PlatformException("The X11 display does not offer " + name + "."))
                : new(new X11Extension(data[9], data[10], data[11]));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal static Result<PlatformException> InitializeInput(X11Connection connection, out byte opcode, out bool deviceSources)
    {
        opcode = 0;
        deviceSources = false;
        var extension = Require(connection, "XInputExtension");
        if (!extension.IsSuccess)
        {
            return new(extension.Error);
        }

        opcode = extension.Value.Opcode;
        nint reply = XcbExtensions.InputVersionReply(connection.Handle,
            XcbExtensions.InputVersion(connection.Handle, 2, 2), out nint error);
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply == 0 || ((ushort*)reply)[4] < 2)
            {
                return new(new PlatformException("SoloUI requires XInput2 on X11."));
            }

            deviceSources = ((ushort*)reply)[4] > 2 || ((ushort*)reply)[5] >= 1;
            connection.DirectTouchAvailable = ((ushort*)reply)[4] > 2 || ((ushort*)reply)[5] >= 2;
            return default;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal static Result<PlatformException> WatchInputDevices(X11Connection connection)
    {
        uint* mask = stackalloc uint[2];
        mask[0] = 1u << 16;
        mask[1] = (1u << 11) | (1u << 1);
        return connection.Check(XcbExtensions.InputSelect(connection.Handle, connection.Screen.Root, 1, mask));
    }

    internal static Result<PlatformException> SelectInput(X11Connection connection, uint window)
    {
        // XIAllMasterDevices, one 32-bit mask. Do not also select emulated core
        // input: doing so would deliver every pointer/key event twice.
        uint* mask = stackalloc uint[2];
        mask[0] = 1 | (1u << 16);
        mask[1] = 4 | 8 | 16 | 32 | 64 | 128 | 256 | 512 | 1024;
        if (connection.DirectTouchAvailable) { mask[1] |= (1u << 18) | (1u << 19) | (1u << 20); }
        return connection.Check(XcbExtensions.InputSelect(connection.Handle, window, 1, mask));
    }
}

internal readonly record struct X11Extension(byte Opcode, byte FirstEvent, byte FirstError);
