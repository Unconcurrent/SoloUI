using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static unsafe partial class XcbExtensions
{
    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_poll_for_reply")]
    internal static partial int PollReply(nint connection, uint sequence, out nint reply, out nint error);

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_discard_reply")]
    internal static partial void DiscardReply(nint connection, uint sequence);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_query_version")]
    internal static partial XcbCookie RandrVersion(nint connection, uint major, uint minor);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_query_version_reply")]
    internal static partial nint RandrVersionReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_select_input_checked")]
    internal static partial XcbCookie RandrSelect(nint connection, uint window, ushort mask);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_get_screen_resources")]
    internal static partial XcbCookie RandrResources(nint connection, uint window);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_get_screen_resources_crtcs")]
    internal static partial nint ResourceControllers(nint reply);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_get_crtc_info")]
    internal static partial XcbCookie Controller(nint connection, uint controller, uint configurationTimestamp);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_get_monitors")]
    internal static partial XcbCookie RandrMonitors(nint connection, uint window, byte activeOnly);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_get_monitors_monitors_iterator")]
    internal static partial XcbScreenIterator MonitorIterator(nint reply);

    [LibraryImport("libxcb-randr.so.0", EntryPoint = "xcb_randr_monitor_info_next")]
    internal static partial void NextMonitor(ref XcbScreenIterator iterator);

    [LibraryImport("libxcb-xinput.so.0", EntryPoint = "xcb_input_xi_query_version")]
    internal static partial XcbCookie InputVersion(nint connection, ushort major, ushort minor);

    [LibraryImport("libxcb-xinput.so.0", EntryPoint = "xcb_input_xi_query_version_reply")]
    internal static partial nint InputVersionReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport("libxcb-xinput.so.0", EntryPoint = "xcb_input_xi_select_events_checked")]
    internal static partial XcbCookie InputSelect(nint connection, uint window, ushort count, void* masks);
    [LibraryImport("libxcb-xinput.so.0", EntryPoint = "xcb_input_xi_ungrab_device_checked")]
    internal static partial XcbCookie UngrabInput(nint connection, uint timestamp, ushort device);
}
