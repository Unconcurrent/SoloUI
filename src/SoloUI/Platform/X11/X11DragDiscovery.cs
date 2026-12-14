using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal static unsafe class X11DragDiscovery
{
    internal static X11DragDestination Find(X11Connection connection, X11Atoms atoms, uint source, Point rootPosition)
    {
        uint child = connection.Screen.Root;
        for (int depth = 0; child != 0 && depth < 64; depth++)
        {
            if (child != source)
            {
                uint receiver = Proxy(connection, atoms, child);
                int version = receiver == source ? 0 : Version(connection, atoms, receiver);
                if (version >= 3) { return new(child, receiver, version); }
            }

            var translated = X11Coordinates.TranslateWithChild(connection, connection.Screen.Root, child, rootPosition);
            uint next = translated.IsSuccess ? translated.Value.Child : 0;
            if (next == child) { break; }
            child = next;
        }
        return default;
    }

    private static uint Proxy(X11Connection connection, X11Atoms atoms, uint window)
    {
        uint proxy = ReadWord(connection, window, atoms["XdndProxy"], 33);
        return proxy != 0 && ReadWord(connection, proxy, atoms["XdndProxy"], 33) == proxy ? proxy : window;
    }

    private static int Version(X11Connection connection, X11Atoms atoms, uint window)
        => (int)Math.Min(5, ReadWord(connection, window, atoms["XdndAware"], 4));

    private static uint ReadWord(X11Connection connection, uint window, uint property, uint type)
    {
        var read = X11PropertyReply.Read(connection, window, property, type, 4);
        if (!read.IsSuccess) { return 0; }
        using var value = read.Value;
        return value.Type == type && value.Format == 32 && value.Bytes.Length == 4 ? MemoryMarshal.Read<uint>(value.Bytes) : 0;
    }
}

internal readonly record struct X11DragDestination(uint Window, uint Receiver, int Version);
