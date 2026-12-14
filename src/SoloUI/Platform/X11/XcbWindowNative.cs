using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal static unsafe partial class XcbWindowNative
{
    private const string _library = "libxcb.so.1";

    [LibraryImport(_library, EntryPoint = "xcb_change_window_attributes")]
    internal static partial XcbCookie Attributes(nint connection, uint window, uint mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_change_window_attributes_checked")]
    internal static partial XcbCookie AttributesChecked(nint connection, uint window, uint mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_create_window_checked")]
    internal static partial XcbCookie Create(nint connection, byte depth, uint window, uint parent,
        short x, short y, ushort width, ushort height, ushort border, ushort windowClass, uint visual, uint mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_destroy_window")]
    internal static partial XcbCookie Destroy(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_map_window")]
    internal static partial XcbCookie Map(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_map_window_checked")]
    internal static partial XcbCookie MapChecked(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_unmap_window")]
    internal static partial XcbCookie Unmap(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_configure_window")]
    internal static partial XcbCookie Configure(nint connection, uint window, ushort mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_configure_window_checked")]
    internal static partial XcbCookie ConfigureChecked(nint connection, uint window, ushort mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_change_property")]
    internal static partial XcbCookie SetProperty(nint connection, byte mode, uint window, uint property,
        uint type, byte format, uint count, void* data);

    [LibraryImport(_library, EntryPoint = "xcb_change_property_checked")]
    internal static partial XcbCookie SetPropertyChecked(nint connection, byte mode, uint window, uint property,
        uint type, byte format, uint count, void* data);

    [LibraryImport(_library, EntryPoint = "xcb_delete_property")]
    internal static partial XcbCookie DeleteProperty(nint connection, uint window, uint property);

    [LibraryImport(_library, EntryPoint = "xcb_get_property")]
    internal static partial XcbCookie GetProperty(nint connection, byte delete, uint window, uint property,
        uint type, uint offset, uint length);

    [LibraryImport(_library, EntryPoint = "xcb_get_property_reply")]
    internal static partial nint PropertyReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_get_property_value")]
    internal static partial nint PropertyValue(nint reply);

    [LibraryImport(_library, EntryPoint = "xcb_get_property_value_length")]
    internal static partial int PropertyLength(nint reply);

    [LibraryImport(_library, EntryPoint = "xcb_send_event")]
    internal static partial XcbCookie SendEvent(nint connection, byte propagate, uint destination, uint mask, void* data);

    [LibraryImport("libxcb.so.1", EntryPoint = "xcb_send_event_checked")]
    internal static partial XcbCookie SendEventChecked(nint connection, byte propagate, uint destination, uint mask, void* data);

    [LibraryImport(_library, EntryPoint = "xcb_create_gc_checked")]
    internal static partial XcbCookie CreateGraphics(nint connection, uint context, uint drawable, uint mask, void* values);

    [LibraryImport(_library, EntryPoint = "xcb_free_gc")]
    internal static partial XcbCookie FreeGraphics(nint connection, uint context);

    [LibraryImport(_library, EntryPoint = "xcb_put_image")]
    internal static partial XcbCookie PutImage(nint connection, byte format, uint drawable, uint context,
        ushort width, ushort height, short x, short y, byte leftPad, byte depth, uint length, byte* pixels);

    [LibraryImport(_library, EntryPoint = "xcb_translate_coordinates")]
    internal static partial XcbCookie Translate(nint connection, uint source, uint destination, short x, short y);

    [LibraryImport(_library, EntryPoint = "xcb_translate_coordinates_reply")]
    internal static partial nint TranslateReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_query_tree")]
    internal static partial XcbCookie QueryTree(nint connection, uint window);

    [LibraryImport(_library, EntryPoint = "xcb_query_tree_reply")]
    internal static partial nint QueryTreeReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_get_geometry")]
    internal static partial XcbCookie GetGeometry(nint connection, uint drawable);

    [LibraryImport(_library, EntryPoint = "xcb_get_geometry_reply")]
    internal static partial nint GetGeometryReply(nint connection, XcbCookie cookie, out nint error);

    [LibraryImport(_library, EntryPoint = "xcb_set_input_focus")]
    internal static partial XcbCookie Focus(nint connection, byte revertTo, uint window, uint timestamp);

    [LibraryImport(_library, EntryPoint = "xcb_create_colormap_checked")]
    internal static partial XcbCookie CreateColormap(nint connection, byte allocate, uint colormap, uint window, uint visual);

    [LibraryImport(_library, EntryPoint = "xcb_free_colormap")]
    internal static partial XcbCookie FreeColormap(nint connection, uint colormap);

    [LibraryImport(_library, EntryPoint = "xcb_screen_allowed_depths_iterator")]
    internal static partial XcbScreenIterator Depths(XcbScreen* screen);

    [LibraryImport(_library, EntryPoint = "xcb_depth_next")]
    internal static partial void NextDepth(ref XcbScreenIterator iterator);

    [LibraryImport(_library, EntryPoint = "xcb_depth_visuals_iterator")]
    internal static partial XcbScreenIterator Visuals(nint depth);

    [LibraryImport(_library, EntryPoint = "xcb_visualtype_next")]
    internal static partial void NextVisual(ref XcbScreenIterator iterator);

    [LibraryImport(_library, EntryPoint = "xcb_setup_pixmap_formats_iterator")]
    internal static partial XcbScreenIterator Formats(nint setup);

    [LibraryImport(_library, EntryPoint = "xcb_format_next")]
    internal static partial void NextFormat(ref XcbScreenIterator iterator);
}
