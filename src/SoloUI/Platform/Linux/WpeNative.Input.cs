using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

internal enum WpeEventKind { PointerDown = 1, PointerUp, PointerMove, PointerEnter, PointerLeave, Scroll, KeyDown, KeyUp }

[SupportedOSPlatform("linux")]
internal static partial class WpeNative
{
    [LibraryImport(_library, EntryPoint = "wpe_view_event")]
    internal static partial void SendEvent(nint view, nint input);

    [LibraryImport(_library, EntryPoint = "wpe_event_unref")]
    internal static partial void ReleaseEvent(nint input);

    [LibraryImport(_library, EntryPoint = "wpe_event_pointer_button_new")]
    internal static partial nint NewButtonEvent(WpeEventKind kind, nint view, int source, uint time, uint modifiers, uint button,
        double x, double y, uint count);

    [LibraryImport(_library, EntryPoint = "wpe_event_pointer_move_new")]
    internal static partial nint NewMotionEvent(WpeEventKind kind, nint view, int source, uint time, uint modifiers, double x,
        double y, double dx, double dy);

    [LibraryImport(_library, EntryPoint = "wpe_event_scroll_new")]
    internal static partial nint NewScrollEvent(nint view, int source, uint time, uint modifiers, double dx, double dy,
        int precise, int stop, double x, double y);

    [LibraryImport(_library, EntryPoint = "wpe_event_keyboard_new")]
    internal static partial nint NewKeyEvent(WpeEventKind kind, nint view, int source, uint time, uint modifiers, uint code,
        uint symbol);

    [LibraryImport(_library, EntryPoint = "webkit_input_method_context_get_type")]
    internal static partial nuint InputMethodType();

    [LibraryImport(_library, EntryPoint = "webkit_input_method_context_get_input_purpose")]
    internal static partial int InputPurpose(nint context);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_set_input_method_context")]
    internal static partial void SetInputMethod(nint web, nint context);

    [LibraryImport(_library, EntryPoint = "webkit_web_view_get_user_content_manager")]
    internal static partial nint ContentManager(nint web);

    [LibraryImport(_library, EntryPoint = "webkit_user_script_new_for_world", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint NewUserScript(string source, int frames, int injectionTime, string world, nint allow, nint block);

    [LibraryImport(_library, EntryPoint = "webkit_user_script_unref")]
    internal static partial void UnrefUserScript(nint script);

    [LibraryImport(_library, EntryPoint = "webkit_user_content_manager_add_script")]
    internal static partial void AddUserScript(nint manager, nint script);

    [LibraryImport(_library, EntryPoint = "webkit_user_content_manager_register_script_message_handler",
        StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int RegisterInputMessage(nint manager, string name, string world);

    [LibraryImport(_library, EntryPoint = "jsc_value_to_double")]
    internal static partial double ToDouble(nint value);

    private static readonly string[] _inputExports =
    [
        "wpe_view_event",
        "wpe_event_unref",
        "wpe_event_pointer_button_new",
        "wpe_event_pointer_move_new",
        "wpe_event_scroll_new",
        "wpe_event_keyboard_new",
        "webkit_input_method_context_get_type",
        "webkit_input_method_context_get_input_purpose",
        "webkit_web_view_set_input_method_context",
        "webkit_web_view_get_user_content_manager",
        "webkit_user_script_new_for_world",
        "webkit_user_script_unref",
        "webkit_user_content_manager_add_script",
        "webkit_user_content_manager_register_script_message_handler",
        "jsc_value_to_double",
    ];
}
