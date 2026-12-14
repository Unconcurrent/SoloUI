using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static unsafe partial class XcbCursorNative
{
    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_query_pict_formats")]
    internal static partial XcbCookie Formats(nint connection);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_query_pict_formats_reply")]
    internal static partial nint FormatsReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_query_pict_formats_formats_iterator")]
    internal static partial XcbScreenIterator FormatIterator(nint reply);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_pictforminfo_next")]
    internal static partial void NextFormat(ref XcbScreenIterator iterator);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_create_picture_checked")]
    internal static partial XcbCookie Picture(nint connection, uint picture, uint drawable, uint format, uint mask, void* values);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_free_picture")]
    internal static partial XcbCookie FreePicture(nint connection, uint picture);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_create_cursor_checked")]
    internal static partial XcbCookie Cursor(nint connection, uint cursor, uint picture, ushort x, ushort y);

    [LibraryImport("libxcb-render.so.0", EntryPoint = "xcb_render_create_anim_cursor_checked")]
    internal static partial XcbCookie AnimatedCursor(nint connection, uint cursor, uint count, X11AnimatedFrame* frames);

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_create_pixmap_checked")]
    internal static partial XcbCookie Pixmap(nint connection, byte depth, uint pixmap, uint drawable, ushort width, ushort height);

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_free_pixmap")]
    internal static partial XcbCookie FreePixmap(nint connection, uint pixmap);

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_free_cursor")]
    internal static partial XcbCookie FreeCursor(nint connection, uint cursor);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct X11AnimatedFrame(uint Cursor, uint Delay);
