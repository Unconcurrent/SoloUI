using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static unsafe partial class X11GrabNative
{
    private const string _library = "libxcb-xinput.so.0";

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_query_device")]
    internal static partial XcbCookie Query(nint connection, ushort device);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_query_device_reply")]
    internal static partial nint QueryReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_query_device_infos_iterator")]
    internal static partial XcbScreenIterator Devices(nint reply);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_device_info_next")]
    internal static partial void NextDevice(ref XcbScreenIterator iterator);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_device_info_classes_iterator")]
    internal static partial XcbScreenIterator DeviceClasses(nint info);

    [LibraryImport(_library, EntryPoint = "xcb_input_list_input_devices")]
    internal static partial XcbCookie ListDevices(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_input_list_input_devices_reply")]
    internal static partial nint ListDevicesReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_input_list_input_devices_devices_iterator")]
    internal static partial XcbScreenIterator LegacyDevices(nint reply);

    [LibraryImport(_library, EntryPoint = "xcb_input_device_info_next")]
    internal static partial void NextLegacyDevice(ref XcbScreenIterator iterator);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_grab_device")]
    internal static partial XcbCookie Grab(nint connection, uint window, uint timestamp, uint cursor, ushort device,
        byte mode, byte pairedMode, byte ownerEvents, ushort maskLength, uint* mask);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_grab_device_reply")]
    internal static partial nint GrabReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_input_xi_allow_events_checked")]
    internal static partial XcbCookie AllowEvents(nint connection, uint timestamp, ushort device, byte mode,
        uint touchId, uint grabWindow);
}
