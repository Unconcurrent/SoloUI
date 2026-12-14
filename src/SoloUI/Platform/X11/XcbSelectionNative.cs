using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static partial class XcbSelectionNative
{
    private const string _library = "libxcb.so.1";

    [LibraryImport(_library, EntryPoint = "xcb_get_window_attributes")]
    internal static partial XcbCookie WindowAttributes(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_get_window_attributes_reply")]
    internal static partial nint AttributesReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_change_property_checked")]
    internal static unsafe partial XcbCookie SetProperty(nint connection, byte mode, uint window, uint property,
        uint type, byte format, uint count, void* data);

    [LibraryImport(_library, EntryPoint = "xcb_send_event_checked")]
    internal static unsafe partial XcbCookie SendEvent(nint connection, byte propagate, uint window, uint mask, void* data);

    [LibraryImport(_library, EntryPoint = "xcb_get_selection_owner")]
    internal static partial XcbCookie Owner(nint connection, uint selection);

    [LibraryImport(_library, EntryPoint = "xcb_get_selection_owner_reply")]
    internal static partial nint OwnerReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_set_selection_owner")]
    internal static partial XcbCookie SetOwner(nint connection, uint window, uint selection, uint time);

    [LibraryImport(_library, EntryPoint = "xcb_convert_selection")]
    internal static partial XcbCookie Convert(nint connection, uint requestor, uint selection, uint target, uint property, uint time);

    [LibraryImport(_library, EntryPoint = "xcb_change_window_attributes_checked")]
    internal static unsafe partial XcbCookie Attributes(nint connection, uint window, uint mask, void* values);
}
