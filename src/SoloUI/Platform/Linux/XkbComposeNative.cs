using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

// Compose is the dead-key fallback, not an implementation of an input method.
// When text-input-v3 is active its committed text must not be duplicated here.
internal static unsafe partial class XkbComposeNative
{
    private const string _library = "libxkbcommon.so.0";

    [LibraryImport(_library, EntryPoint = "xkb_compose_table_new_from_locale")]
    internal static partial nint CreateTable(nint context, byte* locale, uint flags);

    [LibraryImport(_library, EntryPoint = "xkb_compose_table_unref")]
    internal static partial void ReleaseTable(nint table);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_new")]
    internal static partial nint CreateState(nint table, uint flags);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_unref")]
    internal static partial void ReleaseState(nint state);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_feed")]
    internal static partial int Feed(nint state, uint symbol);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_get_status")]
    internal static partial int GetStatus(nint state);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_reset")]
    internal static partial void Reset(nint state);

    [LibraryImport(_library, EntryPoint = "xkb_compose_state_get_utf8")]
    internal static partial int GetText(nint state, byte* buffer, nuint size);
}
