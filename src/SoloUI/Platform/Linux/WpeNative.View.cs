using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static partial class WpeNative
{
    private const string _library = "libWPEWebKit-2.0.so.1";
    private static nint _engine;

    internal static unsafe bool IsAvailable()
    {
        if (_engine != 0) { return true; }
        if (!NativeLibrary.TryLoad(_library, out nint handle)) { return false; }
        if (HasExports(handle, _viewExports) && HasExports(handle, _inputExports) && HasExports(handle, _requestsExports)
            && HasExports(handle, _compositionExports)
            && (MajorVersion() > 2 || (MajorVersion() == 2 && MinorVersion() >= 54)))
        {
            _engine = handle;
            return true;
        }

        NativeLibrary.Free(handle);
        return false;
    }

    private static bool HasExports(nint handle, ReadOnlySpan<string> exports)
    {
        foreach (string symbol in exports)
        {
            if (!NativeLibrary.TryGetExport(handle, symbol, out _)) { return false; }
        }
        return true;
    }

    [LibraryImport(_library, EntryPoint = "webkit_get_major_version")]
    internal static partial uint MajorVersion();

    [LibraryImport(_library, EntryPoint = "webkit_get_minor_version")]
    internal static partial uint MinorVersion();

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_type")]
    internal static partial nuint WebViewType();

    [LibraryImport(_library, EntryPoint = "wpe_display_headless_new")]
    internal static partial nint NewDisplay();

    [LibraryImport(_library, EntryPoint = "wpe_display_connect")]
    internal static partial int ConnectDisplay(nint display, out nint error);

    [LibraryImport(_library, EntryPoint = "wpe_display_create_toplevel")]
    internal static partial nint NewToplevel(nint display, uint maxViews);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_wpe_view")]
    internal static partial nint GetView(nint web);

    [LibraryImport(_library, EntryPoint = "wpe_view_set_toplevel")]
    internal static partial void SetToplevel(nint view, nint toplevel);

    [LibraryImport(_library, EntryPoint = "wpe_view_set_visible")]
    internal static partial void SetVisible(nint view, int visible);

    [LibraryImport(_library, EntryPoint = "wpe_toplevel_resize")]
    internal static partial int Resize(nint toplevel, int width, int height);

    [LibraryImport(_library, EntryPoint = "wpe_toplevel_scale_changed")]
    internal static partial void Scale(nint toplevel, double scale);

    [LibraryImport(_library, EntryPoint = "wpe_toplevel_state_changed")]
    internal static partial void SetToplevelState(nint toplevel, int state);

    [LibraryImport(_library, EntryPoint = "wpe_view_focus_in")]
    internal static partial void FocusIn(nint view);

    [LibraryImport(_library, EntryPoint = "wpe_view_focus_out")]
    internal static partial void FocusOut(nint view);

    [LibraryImport(_library, EntryPoint = "wpe_view_get_has_focus")]
    internal static partial int HasFocus(nint view);

    [LibraryImport(_library, EntryPoint = "wpe_buffer_get_width")]
    internal static partial int BufferWidth(nint buffer);

    [LibraryImport(_library, EntryPoint = "wpe_buffer_get_height")]
    internal static partial int BufferHeight(nint buffer);

    [LibraryImport(_library, EntryPoint = "wpe_buffer_import_to_pixels")]
    internal static partial nint ImportPixels(nint buffer, out nint error);

    [LibraryImport(_library, EntryPoint = "webkit_network_session_new_ephemeral")]
    internal static partial nint NewEphemeralSession();

    [LibraryImport(_library, EntryPoint = "webkit_network_session_new", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint NewPersistentSession(string data, string cache);

    private static readonly string[] _viewExports =
    [
        "webkit_get_major_version",
        "webkit_get_minor_version",
        "webkit_web_view_get_type",
        "wpe_display_headless_new",
        "wpe_display_connect",
        "wpe_display_create_toplevel",
        "webkit_web_view_get_wpe_view",
        "wpe_view_set_toplevel",
        "wpe_view_set_visible",
        "wpe_toplevel_resize",
        "wpe_toplevel_scale_changed",
        "wpe_toplevel_state_changed",
        "wpe_view_focus_in",
        "wpe_view_focus_out",
        "wpe_view_get_has_focus",
        "wpe_buffer_get_width",
        "wpe_buffer_get_height",
        "wpe_buffer_import_to_pixels",
        "webkit_network_session_new_ephemeral",
        "webkit_network_session_new",
    ];
}
