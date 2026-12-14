using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

// This ABI is shared by Wayland keymaps and the later X11 backend. Keycodes and
// modifier masks are native XKB values; portable input types belong to the core.
internal static unsafe partial class XkbNative
{
    private const string _library = "libxkbcommon.so.0";

    [LibraryImport(_library, EntryPoint = "xkb_context_new")]
    internal static partial nint CreateContext(uint flags);

    [LibraryImport(_library, EntryPoint = "xkb_context_unref")]
    internal static partial void ReleaseContext(nint context);

    // The length excludes the Wayland keymap event's trailing NUL byte.
    [LibraryImport(_library, EntryPoint = "xkb_keymap_new_from_buffer")]
    internal static partial nint CreateKeymap(nint context, byte* buffer, nuint length, uint format, uint flags);

    [LibraryImport(_library, EntryPoint = "xkb_keymap_unref")]
    internal static partial void ReleaseKeymap(nint keymap);

    [LibraryImport(_library, EntryPoint = "xkb_keymap_key_repeats")]
    internal static partial int KeyRepeats(nint keymap, uint keycode);

    [LibraryImport(_library, EntryPoint = "xkb_state_new")]
    internal static partial nint CreateState(nint keymap);

    [LibraryImport(_library, EntryPoint = "xkb_state_unref")]
    internal static partial void ReleaseState(nint state);

    // Wayland supplies the complete modifier/group state. Do not also apply
    // xkb_state_update_key, which would count modifier transitions twice.
    [LibraryImport(_library, EntryPoint = "xkb_state_update_mask")]
    internal static partial uint UpdateMask(
        nint state,
        uint depressedModifiers,
        uint latchedModifiers,
        uint lockedModifiers,
        uint depressedLayout,
        uint latchedLayout,
        uint lockedLayout);

    [LibraryImport(_library, EntryPoint = "xkb_state_key_get_one_sym")]
    internal static partial uint GetKeySymbol(nint state, uint keycode);

    [LibraryImport(_library, EntryPoint = "xkb_state_key_get_layout")]
    internal static partial uint GetKeyLayout(nint state, uint keycode);

    [LibraryImport(_library, EntryPoint = "xkb_keymap_key_get_syms_by_level")]
    internal static partial int GetSymbolsByLevel(nint keymap, uint keycode, uint layout, uint level, uint** symbols);

    [LibraryImport(_library, EntryPoint = "xkb_keysym_to_utf32")]
    internal static partial uint GetCharacter(uint symbol);

    // Returns the required UTF-8 byte count, excluding the terminator, even when
    // the supplied buffer is too small. A caller must not decode truncated text.
    [LibraryImport(_library, EntryPoint = "xkb_state_key_get_utf8")]
    internal static partial int GetKeyText(nint state, uint keycode, byte* buffer, nuint size);

    [LibraryImport(_library, EntryPoint = "xkb_state_mod_name_is_active")]
    internal static partial int IsModifierActive(nint state, byte* name, uint components);
}
