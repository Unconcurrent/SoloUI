using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static unsafe partial class WpeNative
{
    [LibraryImport(_library, EntryPoint = "wpe_display_get_type")]
    internal static partial nuint DisplayType();

    [LibraryImport(_library, EntryPoint = "wpe_view_get_type")]
    internal static partial nuint ViewType();

    [LibraryImport(_library, EntryPoint = "wpe_toplevel_headless_get_type")]
    internal static partial nuint HeadlessToplevelType();

    [LibraryImport(_library, EntryPoint = "wpe_display_get_egl_display")]
    internal static partial nint EglDisplay(nint display, nint* error);

    [LibraryImport(_library, EntryPoint = "wpe_display_get_drm_device")]
    internal static partial nint DrmDevice(nint display);

    [LibraryImport(_library, EntryPoint = "wpe_display_set_available_input_devices")]
    internal static partial void SetAvailableInputDevices(nint display, uint devices);

    [LibraryImport(_library, EntryPoint = "wpe_view_buffer_rendered")]
    internal static partial void FrameRendered(nint view, nint buffer);

    [LibraryImport(_library, EntryPoint = "wpe_view_buffer_released")]
    internal static partial void FrameReleased(nint view, nint buffer);

    private static readonly string[] _compositionExports =
    [
        "wpe_display_get_type",
        "wpe_view_get_type",
        "wpe_toplevel_headless_get_type",
        "wpe_display_get_egl_display",
        "wpe_display_get_drm_device",
        "wpe_display_set_available_input_devices",
        "wpe_view_buffer_rendered",
        "wpe_view_buffer_released",
    ];
}
