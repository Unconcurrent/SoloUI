using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

// The surface owns the window, the layer and the color space. The window owns the view.
internal readonly record struct MacSurfaceNative(nint Window, nint View, nint Layer, nint ColorSpace)
{
    internal static Result<MacSurfaceNative, PlatformException> Create(MacRect content, nuint style, bool hostsBackdrop = false)
    {
        nint allocated = Get(MacWindowCallbacks.WindowClass, Selector("alloc"));
        nint native = InitWindow(allocated, Selector("initWithContentRect:styleMask:backing:defer:"), content, style, 2, 0);
        if (native == 0) { return new(new PlatformException("AppKit refused to create the surface.")); }

        nint view = 0;
        nint container = 0;
        nint layer = 0;
        nint colorSpace = 0;
        bool transferred = false;
        try
        {
            Send(native, Selector("setReleasedWhenClosed:"), (byte)0);
            Send(native, Selector("setAcceptsMouseMovedEvents:"), (byte)1);
            Send(native, Selector("setDelegate:"), native);
            view = Get(Get(MacTextView.ViewClass, Selector("alloc")), Selector("initWithFrame:"), content);
            // OpenGL replaces the view's layer, so the view alone does not keep this one alive.
            layer = Get(Get(Class("CALayer"), Selector("alloc")), Selector("init"));
            nint space = Get(Class("NSColorSpace"), Selector("sRGBColorSpace"));
            nint borrowedSpace = Get(space, Selector("CGColorSpace"));
            if (view == 0 || layer == 0 || borrowedSpace == 0)
            {
                return new(new PlatformException("AppKit could not create the surface's sRGB presentation layer."));
            }

            colorSpace = MacGraphics.Retain(borrowedSpace);
            Send(view, Selector("setLayer:"), layer);
            Send(view, Selector("setWantsLayer:"), (byte)1);
            if (hostsBackdrop)
            {
                container = Get(Get(Class("NSView"), Selector("alloc")), Selector("initWithFrame:"), content);
                if (container == 0) { return new(new PlatformException("AppKit could not create the window content view.")); }
                // Keep the input view in place when its backdrop changes.
                SizeWithParent(view);
                Send(container, Selector("addSubview:"), view);
            }
            Send(native, Selector("setContentView:"), container == 0 ? view : container);
            Boolean(native, Selector("makeFirstResponder:"), view);
            MacDragPasteboard.Register(view);
            MacDirectTouchRecognizer.Install(view);
            AddTrackingArea(view);
            transferred = true;
            return new(new MacSurfaceNative(native, view, layer, colorSpace));
        }
        finally
        {
            Send(container, Selector("release"));
            Send(view, Selector("release"));
            if (!transferred) { Release(native, layer, colorSpace); }
        }
    }

    internal static void SizeWithParent(nint view)
    {
        const int widthAndHeightSizable = 18;
        Send(view, Selector("setAutoresizingMask:"), (nint)widthAndHeightSizable);
    }

    private static void AddTrackingArea(nint view)
    {
        const nuint activeAppVisibleTrackingAndCursor = 0x647;
        nint area = Get(Get(Class("NSTrackingArea"), Selector("alloc")), Selector("initWithRect:options:owner:userInfo:"),
            default, activeAppVisibleTrackingAndCursor, view, 0);
        Send(view, Selector("addTrackingArea:"), area);
        Send(area, Selector("release"));
    }

    internal static void Release(nint window, nint layer, nint colorSpace)
    {
        if (colorSpace != 0) { MacGraphics.Release(colorSpace); }
        Send(window, Selector("setDelegate:"), (nint)0);
        Send(window, Selector("close"));
        Send(window, Selector("release"));
        Send(layer, Selector("release"));
    }
}
