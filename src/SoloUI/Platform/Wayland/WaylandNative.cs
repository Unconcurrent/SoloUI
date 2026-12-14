using System.Runtime.InteropServices;

namespace SoloUI.Platform.Wayland;

internal static unsafe partial class WaylandNative
{
    private const string _library = "libwayland-client.so.0";

    [LibraryImport(_library, EntryPoint = "wl_display_connect", SetLastError = true)]
    internal static partial nint Connect(byte* name);

    [LibraryImport(_library, EntryPoint = "wl_display_disconnect")]
    internal static partial void Disconnect(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_get_fd")]
    internal static partial int GetDescriptor(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_dispatch_pending")]
    internal static partial int DispatchPending(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_flush", SetLastError = true)]
    internal static partial int Flush(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_prepare_read")]
    internal static partial int PrepareRead(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_cancel_read")]
    internal static partial void CancelRead(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_read_events", SetLastError = true)]
    internal static partial int ReadEvents(nint display);

    [LibraryImport(_library, EntryPoint = "wl_display_get_error")]
    internal static partial int GetError(nint display);

    [LibraryImport(_library, EntryPoint = "wl_proxy_marshal_array_flags")]
    internal static partial nint MarshalArray(
        nint proxy, uint opcode, nint constructorInterface, uint version, uint flags, WaylandArgument* arguments);

    [LibraryImport(_library, EntryPoint = "wl_proxy_add_dispatcher")]
    internal static partial int AddDispatcher(nint proxy, nint dispatcher, nint implementation, nint userData);

    [LibraryImport(_library, EntryPoint = "wl_proxy_get_user_data")]
    internal static partial nint GetUserData(nint proxy);

    [LibraryImport(_library, EntryPoint = "wl_proxy_get_version")]
    internal static partial uint GetVersion(nint proxy);

    [LibraryImport(_library, EntryPoint = "wl_proxy_destroy")]
    internal static partial void DestroyProxy(nint proxy);
}
