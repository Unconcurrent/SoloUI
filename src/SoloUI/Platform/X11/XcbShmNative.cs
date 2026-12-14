using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static partial class XcbShmNative
{
    private const string _library = "libxcb-shm.so.0";

    [LibraryImport(_library, EntryPoint = "xcb_shm_query_version")]
    internal static partial XcbCookie Version(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_shm_query_version_reply")]
    internal static partial nint VersionReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_shm_attach_fd_checked")]
    internal static partial XcbCookie Attach(nint connection, uint segment, int descriptor, byte readOnly);

    [LibraryImport(_library, EntryPoint = "xcb_shm_detach")]
    internal static partial XcbCookie Detach(nint connection, uint segment);

    [LibraryImport(_library, EntryPoint = "xcb_shm_put_image")]
    internal static partial XcbCookie PutImage(nint connection, uint drawable, uint graphics,
        ushort totalWidth, ushort totalHeight, ushort sourceX, ushort sourceY, ushort sourceWidth, ushort sourceHeight,
        short targetX, short targetY, byte depth, byte format, byte sendEvent, uint segment, uint offset);
}
