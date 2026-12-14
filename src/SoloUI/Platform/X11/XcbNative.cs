using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

// ABI declarations follow the installed libxcb public headers. Cookie values
// stay distinct from resource IDs, and every allocated event/reply is freed.
internal static unsafe partial class XcbNative
{
    private const string _library = "libxcb.so.1";

    [LibraryImport(_library, EntryPoint = "xcb_connect", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint Connect(string? display, out int screen);

    [LibraryImport(_library, EntryPoint = "xcb_disconnect")]
    internal static partial void Disconnect(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_connection_has_error")]
    internal static partial int ConnectionError(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_get_file_descriptor")]
    internal static partial int Descriptor(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_get_setup")]
    internal static partial nint Setup(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_setup_roots_iterator")]
    internal static partial XcbScreenIterator Roots(nint setup);

    [LibraryImport(_library, EntryPoint = "xcb_screen_next")]
    internal static partial void NextScreen(ref XcbScreenIterator iterator);

    [LibraryImport(_library, EntryPoint = "xcb_generate_id")]
    internal static partial uint GenerateId(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_flush")]
    internal static partial int Flush(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_poll_for_event")]
    internal static partial nint PollEvent(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_poll_for_queued_event")]
    internal static partial nint QueuedEvent(nint connection);

    [LibraryImport(_library, EntryPoint = "xcb_request_check")]
    internal static partial nint Check(nint connection, XcbCookie cookie);

    [LibraryImport(_library, EntryPoint = "xcb_intern_atom")]
    internal static partial XcbCookie InternAtom(nint connection, byte onlyIfExists, ushort length, byte* name);

    [LibraryImport(_library, EntryPoint = "xcb_intern_atom_reply")]
    internal static partial nint AtomReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_query_extension")]
    internal static partial XcbCookie QueryExtension(nint connection, ushort length, byte* name);

    [LibraryImport(_library, EntryPoint = "xcb_query_extension_reply")]
    internal static partial nint ExtensionReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_get_maximum_request_length")]
    internal static partial uint MaximumRequestLength(nint connection);

    [LibraryImport("libc", EntryPoint = "free")]
    internal static partial void Free(nint memory);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct XcbCookie(uint Sequence);

[StructLayout(LayoutKind.Sequential)]
internal struct XcbScreenIterator
{
    internal nint Data;
    internal int Remaining;
    internal int Index;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XcbScreen
{
    internal uint Root;
    internal uint DefaultColormap;
    internal uint WhitePixel;
    internal uint BlackPixel;
    internal uint InputMasks;
    internal ushort Width;
    internal ushort Height;
    internal ushort MillimetersWidth;
    internal ushort MillimetersHeight;
    internal ushort MinimumMaps;
    internal ushort MaximumMaps;
    internal uint RootVisual;
    internal byte BackingStores;
    internal byte SaveUnders;
    internal byte RootDepth;
    internal byte DepthCount;
}
