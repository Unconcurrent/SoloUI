using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static unsafe partial class X11ImeNative
{
    internal const string Library = "libxcb-imdkit.so.1";

    [LibraryImport(Library, EntryPoint = "xcb_xim_create")]
    internal static partial nint Create(nint connection, int screen, byte* name);

    [LibraryImport(Library, EntryPoint = "xcb_xim_destroy")]
    internal static partial void Destroy(nint im);

    [LibraryImport(Library, EntryPoint = "xcb_xim_open")]
    internal static partial byte Open(nint im, nint callback, byte reconnect, nint data);

    [LibraryImport(Library, EntryPoint = "xcb_xim_close")]
    internal static partial void Close(nint im);

    [LibraryImport(Library, EntryPoint = "xcb_xim_filter_event")]
    internal static partial byte Filter(nint im, nint nativeEvent);

    [LibraryImport(Library, EntryPoint = "xcb_xim_set_im_callback")]
    internal static partial void SetCallbacks(nint im, X11ImeCallbacks* callbacks, nint data);

    [LibraryImport(Library, EntryPoint = "xcb_xim_set_use_utf8_string")]
    internal static partial void RequestUtf8(nint im, byte enabled);

    [LibraryImport(Library, EntryPoint = "xcb_xim_set_use_compound_text")]
    internal static partial void RequestCompoundText(nint im, byte enabled);

    [LibraryImport(Library, EntryPoint = "xcb_xim_get_encoding")]
    internal static partial int Encoding(nint im);

    [LibraryImport(Library, EntryPoint = "xcb_compound_text_init")]
    internal static partial void InitializeCompoundText();

    [LibraryImport(Library, EntryPoint = "xcb_compound_text_to_utf8")]
    internal static partial byte* ConvertCompoundText(byte* encoded, nuint length, out nuint utf8Length);

    // These projections use only pointer variadics, terminated by a null pointer.
    [LibraryImport(Library, EntryPoint = "xcb_xim_get_im_values")]
    internal static partial byte GetStyleValues(nint im, nint callback, nint data, byte* styleName, nint end);

    [LibraryImport(Library, EntryPoint = "xcb_xim_create_ic")]
    internal static partial byte CreateContext(nint im, nint callback, nint data,
        byte* styleName, uint* style, byte* clientName, uint* window, byte* focusName, uint* focus, nint end);

    [LibraryImport(Library, EntryPoint = "xcb_xim_create_ic")]
    internal static partial byte CreatePositionContext(nint im, nint callback, nint data,
        byte* styleName, uint* style, byte* clientName, uint* window, byte* focusName, uint* focus,
        byte* preeditName, X11ImeNestedList* preedit, nint end);

    [LibraryImport(Library, EntryPoint = "xcb_xim_create_nested_list")]
    internal static partial X11ImeNestedList SpotList(nint im, byte* spotName, X11ImeSpot* spot, nint end);

    [LibraryImport(Library, EntryPoint = "xcb_xim_set_ic_values")]
    internal static partial byte SetSpot(nint im, ushort ic, nint callback, nint data,
        byte* preeditName, X11ImeNestedList* preedit, nint end);

    [LibraryImport(Library, EntryPoint = "xcb_xim_set_ic_focus")]
    internal static partial byte Focus(nint im, ushort context);

    [LibraryImport(Library, EntryPoint = "xcb_xim_unset_ic_focus")]
    internal static partial byte Unfocus(nint im, ushort context);

    [LibraryImport(Library, EntryPoint = "xcb_xim_forward_event")]
    internal static partial byte Forward(nint im, ushort context, X11ImeCoreKey* nativeKey);

    [LibraryImport(Library, EntryPoint = "xcb_xim_destroy_ic")]
    internal static partial byte DestroyContext(nint im, ushort context, nint callback, nint data);
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeCallbacks
{
    internal nint EventMask;
    internal nint Forward;
    internal nint Commit;
    internal nint Geometry;
    internal nint PreeditStart;
    internal nint PreeditDraw;
    internal nint PreeditCaret;
    internal nint PreeditDone;
    internal nint StatusStart;
    internal nint StatusDrawText;
    internal nint StatusDrawBitmap;
    internal nint StatusDone;
    internal nint Sync;
    internal nint Disconnect;
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeCoreKey
{
    internal byte Kind;
    internal byte KeyCode;
    internal ushort Sequence;
    internal uint Time;
    internal uint Root;
    internal uint Window;
    internal uint Child;
    internal short RootX;
    internal short RootY;
    internal short X;
    internal short Y;
    internal ushort State;
    internal byte SameScreen;
    internal byte Unused;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct X11ImeSpot(short X, short Y);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct X11ImeNestedList(nint Data, nuint Length);

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeValueReply
{
    internal ushort Method;
    internal X11ImeAttributes Returned;
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeAttributes
{
    internal uint Count;
    internal nint Items;
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeAttribute
{
    internal ushort Id;
    internal ushort Length;
    internal nint Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeDraw
{
    internal ushort Method;
    internal ushort Context;
    internal uint Caret;
    internal uint ReplacedAt;
    internal uint ReplacedLength;
    internal uint Status;
    internal ushort TextLength;
    internal nint Text;
    internal uint FeedbackCount;
    internal nint Feedback;
}

[StructLayout(LayoutKind.Sequential)]
internal struct X11ImeCaret
{
    internal ushort Method;
    internal ushort Context;
    internal uint Position;
    internal uint Direction;
    internal uint Style;
}
