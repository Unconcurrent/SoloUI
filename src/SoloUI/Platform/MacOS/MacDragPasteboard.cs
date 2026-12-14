using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static class MacDragPasteboard
{
    private const string _files = "public.file-url";
    private const string _text = "public.utf8-plain-text";
    private const string _toolbox = "org.soloui.designer-toolbox";

    internal static void Register(nint view)
    {
        var types = Get(Class("NSMutableArray"), Selector("arrayWithCapacity:"), (nuint)3);
        using var files = new MacString(_files);
        using var text = new MacString(_text);
        using var toolbox = new MacString(_toolbox);
        Send(types, Selector("addObject:"), files.Handle);
        Send(types, Selector("addObject:"), text.Handle);
        Send(types, Selector("addObject:"), toolbox.Handle);
        Send(view, Selector("registerForDraggedTypes:"), types);
    }

    internal static DragData? Read(nint pasteboard, bool content)
    {
        using var files = new MacString(_files);
        using var text = new MacString(_text);
        var types = Get(pasteboard, Selector("types"));
        if (Boolean(types, Selector("containsObject:"), files.Handle) != 0)
        {
            return content ? ReadFiles(pasteboard, files.Handle) : DragData.Announced(false, true);
        }
        if (Boolean(types, Selector("containsObject:"), text.Handle) == 0) { return null; }
        if (!content) { return DragData.Announced(true, false); }
        var value = Get(pasteboard, Selector("stringForType:"), text.Handle);
        return value == 0 ? null : new DragData(MacServices.ReadString(value));
    }

    private static DragData? ReadFiles(nint pasteboard, nint type)
    {
        nint items = Get(pasteboard, Selector("pasteboardItems"));
        int count = checked((int)Get(items, Selector("count")));
        var paths = new List<string>(count);
        for (int index = 0; index < count; index++)
        {
            nint item = Get(items, Selector("objectAtIndex:"), (nuint)index);
            nint value = Get(item, Selector("stringForType:"), type);
            if (value == 0) { return null; }
            nint url = Get(Class("NSURL"), Selector("URLWithString:"), value);
            if (url == 0 || Boolean(url, Selector("isFileURL")) == 0) { return null; }
            nint path = Get(url, Selector("path"));
            var text = path == 0 ? string.Empty : MacServices.ReadString(path);
            if (!Path.IsPathFullyQualified(text)) { return null; }
            paths.Add(text);
        }
        return paths.Count == 0 ? null : new DragData(paths);
    }

    internal static nint CreateItems(DragData data, MacPoint point)
    {
        int count = data.Files?.Count ?? 1;
        nint items = Get(Class("NSMutableArray"), Selector("arrayWithCapacity:"), (nuint)count);
        using var iconName = new MacString("NSActionTemplate");
        nint image = Get(Class("NSImage"), Selector("imageNamed:"), iconName.Handle);
        var frame = new MacRect(point.X - 12, point.Y - 12, 24, 24);
        if (data.Files is { } paths)
        {
            using var type = new MacString(_files);
            foreach (var path in paths)
            {
                using var value = new MacString(path);
                var url = Get(Class("NSURL"), Selector("fileURLWithPath:"), value.Handle);
                if (url == 0 || !Add(items, type.Handle, Get(url, Selector("absoluteString")), frame, image)) { return 0; }
            }
            return items;
        }

        using var format = new MacString(data.Toolbox is null ? _text : _toolbox);
        using var text = new MacString(data.Text ?? "SoloUI designer item");
        return Add(items, format.Handle, text.Handle, frame, image) ? items : 0;
    }

    private static bool Add(nint items, nint type, nint value, MacRect frame, nint image)
    {
        nint backing = Get(Get(Class("NSPasteboardItem"), Selector("alloc")), Selector("init"));
        if (backing == 0) { return false; }
        try
        {
            if (Boolean(backing, Selector("setString:forType:"), value, type) == 0) { return false; }
            nint item = Get(Get(Class("NSDraggingItem"), Selector("alloc")), Selector("initWithPasteboardWriter:"), backing);
            if (item == 0) { return false; }
            try
            {
                Send(item, Selector("setDraggingFrame:contents:"), frame, image);
                Send(items, Selector("addObject:"), item);
                return true;
            }
            finally { Send(item, Selector("release")); }
        }
        finally { Send(backing, Selector("release")); }
    }
}