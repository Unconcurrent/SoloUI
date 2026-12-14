using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacCursors
{
    internal static nint Create(Cursor cursor, nint colorSpace)
    {
        var selector = cursor.Kind switch
        {
            SystemCursor.Arrow => "arrowCursor",
            SystemCursor.IBeam => "IBeamCursor",
            SystemCursor.Hand => "pointingHandCursor",
            SystemCursor.Crosshair => "crosshairCursor",
            SystemCursor.NotAllowed => "operationNotAllowedCursor",
            SystemCursor.Grab => "openHandCursor",
            SystemCursor.Grabbing => "closedHandCursor",
            SystemCursor.ResizeHorizontal => "resizeLeftRightCursor",
            SystemCursor.ResizeVertical => "resizeUpDownCursor",
            SystemCursor.Alias => "dragLinkCursor",
            SystemCursor.Copy => "dragCopyCursor",
            SystemCursor.VerticalText => "IBeamCursorForVerticalLayout",
            SystemCursor.ZoomIn => "zoomInCursor",
            SystemCursor.ZoomOut => "zoomOutCursor",
            _ => null,
        };
        var type = Class("NSCursor");
        if (selector is not null)
        {
            var method = Selector(selector);
            if (Boolean(type, Selector("respondsToSelector:"), method) != 0)
            {
                nint named = Get(type, method);
                if (named != 0) { return Get(named, Selector("retain")); }
            }
        }

        Cursor artwork = cursor.Kind == SystemCursor.Custom ? cursor : CursorArtwork.Get(cursor.Kind);
        nint image = Custom(artwork, colorSpace);
        return image != 0 ? image : Get(Get(type, Selector("arrowCursor")), Selector("retain"));
    }

    private static nint Custom(Cursor cursor, nint colorSpace)
    {
        nint data;
        var pixels = cursor.Pixels;
        fixed (byte* bytes = pixels)
        {
            data = Get(Class("NSData"), Selector("dataWithBytes:length:"), bytes, (nuint)pixels.Length);
        }
        if (data == 0) { return 0; }
        nint provider = MacGraphics.CreateDataProvider(data);
        if (provider == 0) { return 0; }
        nint image = 0;
        nint nativeImage = 0;
        try
        {
            image = MacGraphics.CreateImage((nuint)cursor.PixelWidth, (nuint)cursor.PixelHeight, 8, 32,
                (nuint)cursor.PixelWidth * 4, colorSpace, MacGraphics.PremultipliedBgra, provider, null, 0, 0);
            if (image == 0) { return 0; }
            nativeImage = Get(Get(Class("NSImage"), Selector("alloc")), Selector("initWithCGImage:size:"), image,
                new MacSize(cursor.Size.Width, cursor.Size.Height));
            if (nativeImage == 0) { return 0; }
            return Get(Get(Class("NSCursor"), Selector("alloc")), Selector("initWithImage:hotSpot:"), nativeImage,
                new MacPoint(cursor.HotSpot.X, cursor.HotSpot.Y));
        }
        finally
        {
            Send(nativeImage, Selector("release"));
            if (image != 0) { MacGraphics.Release(image); }
            MacGraphics.Release(provider);
        }
    }
}
