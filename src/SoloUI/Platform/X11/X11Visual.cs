using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal readonly record struct X11Visual(uint Id, byte Depth)
{
    internal static unsafe Result<X11Visual, PlatformException> Find(X11Connection connection, bool alpha, uint preferredVisual = 0)
    {
        // Setup metadata belongs to the live connection. Iterators must point
        // into that storage, never a stack copy of the screen's fixed prefix.
        nint setup = XcbNative.Setup(connection.Handle);
        if (!BitConverter.IsLittleEndian || ((byte*)setup)[30] != 0)
        {
            return new(new PlatformException("The X11 display does not accept the native BGRA8 byte order."));
        }

        for (var depth = XcbWindowNative.Depths((XcbScreen*)connection.ScreenData); depth.Remaining > 0;
            XcbWindowNative.NextDepth(ref depth))
        {
            byte bits = *(byte*)depth.Data;
            if (bits != (alpha ? 32 : connection.Screen.RootDepth) || !HasPackedPixels(setup, bits))
            {
                continue;
            }

            for (var visual = XcbWindowNative.Visuals(depth.Data); visual.Remaining > 0;
                XcbWindowNative.NextVisual(ref visual))
            {
                byte* data = (byte*)visual.Data;
                if ((preferredVisual == 0 || *(uint*)data == preferredVisual) && data[4] == 4 && *(uint*)(data + 8) == 0xff0000
                    && *(uint*)(data + 12) == 0xff00 && *(uint*)(data + 16) == 0xff)
                {
                    return new(new X11Visual(*(uint*)data, bits));
                }
            }
        }

        return new(new PlatformException("The X11 display has no compatible BGRA8 visual."));
    }

    private static unsafe bool HasPackedPixels(nint setup, byte depth)
    {
        for (var format = XcbWindowNative.Formats(setup); format.Remaining > 0; XcbWindowNative.NextFormat(ref format))
        {
            byte* data = (byte*)format.Data;
            if (data[0] == depth && data[1] == 32 && data[2] == 32)
            {
                return true;
            }
        }

        return false;
    }
}
