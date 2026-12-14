using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal static unsafe partial class XkbX11Native
{
    private const string _library = "libxkbcommon-x11.so.0";

    [LibraryImport(_library, EntryPoint = "xkb_x11_setup_xkb_extension")]
    internal static partial int Setup(nint connection, ushort major, ushort minor, uint flags,
        out ushort actualMajor, out ushort actualMinor, out byte firstEvent, out byte firstError);

    [LibraryImport(_library, EntryPoint = "xkb_x11_get_core_keyboard_device_id")]
    internal static partial int CoreKeyboard(nint connection);

    [LibraryImport(_library, EntryPoint = "xkb_x11_keymap_new_from_device")]
    internal static partial nint CreateKeymap(nint context, nint connection, int device, uint flags);

    [LibraryImport(_library, EntryPoint = "xkb_x11_state_new_from_device")]
    internal static partial nint CreateState(nint keymap, nint connection, int device);

    [LibraryImport("libxcb-xkb.so.1", EntryPoint = "xcb_xkb_select_events_aux_checked")]
    internal static partial SoloUI.Platform.X11.XcbCookie SelectEvents(nint connection, ushort device,
        ushort affectWhich, ushort clear, ushort selectAll, ushort affectMap, ushort map, void* details);
}
