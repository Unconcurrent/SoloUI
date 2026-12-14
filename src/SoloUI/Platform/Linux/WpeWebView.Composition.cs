using System.Drawing;
using System.Runtime.InteropServices;
using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal sealed unsafe partial class WpeWebView
{
    private const string _composedOwner = "soloui-wpe-composed-owner";
    private const long _frameIntervalUs = 16667;
    private static nuint _displayType;
    private static nuint _viewType;
    private static Cursor? _hiddenCursor;
    private readonly Queue<NativeFrame> _nativeFrames = new();
    private nint _renderDisplay;
    private uint _frameSource;
    private long _lastFrame;

    private readonly record struct FrameOrigin(long Attachment, long Revision);
    private readonly record struct NativeFrame(nint View, nint Buffer, FrameOrigin Origin);
    private FrameOrigin CurrentFrameOrigin => new(_placement.Attachment, _placement.ViewportRevision);

    private bool CreateComposedDisplay()
    {
        if (_displayType == 0)
        {
            _viewType = RegisterCompositionType(WpeNative.ViewType(), "SoloUIWpeView",
                (nint)(delegate* unmanaged<nint, nint, void>)&InitializeViewClass);
            _displayType = RegisterCompositionType(WpeNative.DisplayType(), "SoloUIWpeDisplay",
                (nint)(delegate* unmanaged<nint, nint, void>)&InitializeDisplayClass);
        }

        _renderDisplay = WpeNative.NewDisplay();
        if (_renderDisplay == 0) { return false; }
        _display = WpeGObject.New(_displayType, 0, null, null);
        if (_display == 0) { return false; }
        WpeGObject.SetData(_display, _composedOwner, GCHandle.ToIntPtr(_callbacks));
        const uint mouseAndKeyboard = 3;
        WpeNative.SetAvailableInputDevices(_display, mouseAndKeyboard);
        return true;
    }

    private static nuint RegisterCompositionType(nuint parent, string name, nint initialize)
    {
        WpeGObject.QueryType(parent, out var type);
        return WpeGObject.RegisterType(parent, name, type.ClassSize, initialize, type.InstanceSize, 0, 0);
    }

    private static nint* ClassMethods(nint instance)
    {
        WpeGObject.QueryType(WpeGObject.TypeFromName("GObject"), out var parent);
        return (nint*)((byte*)instance + parent.ClassSize);
    }

    // These public vfunc offsets are from WPEDisplayClass and WPEViewClass in WPEPlatform 2.54.
    [UnmanagedCallersOnly]
    private static void InitializeDisplayClass(nint instance, nint data)
    {
        var methods = ClassMethods(instance);
        methods[0] = (nint)(delegate* unmanaged<nint, nint*, int>)&ConnectComposedDisplay;
        methods[1] = (nint)(delegate* unmanaged<nint, nint>)&CreateComposedView;
        methods[2] = (nint)(delegate* unmanaged<nint, nint*, nint>)&GetEglDisplay;
        methods[8] = (nint)(delegate* unmanaged<nint, nint>)&GetDrmDevice;
        methods[11] = (nint)(delegate* unmanaged<nint, uint, nint>)&CreateComposedToplevel;
    }

    [UnmanagedCallersOnly]
    private static void InitializeViewClass(nint instance, nint data)
    {
        var methods = ClassMethods(instance);
        methods[1] = (nint)(delegate* unmanaged<nint, nint, nint, uint, nint*, int>)&QueueBuffer;
        methods[4] = (nint)(delegate* unmanaged<nint, nint, void>)&NamedCursor;
        methods[5] = (nint)(delegate* unmanaged<nint, nint, uint, uint, uint, uint, uint, void>)&ImageCursor;
    }

    [UnmanagedCallersOnly]
    private static int ConnectComposedDisplay(nint display, nint* error) => 1;

    [UnmanagedCallersOnly]
    private static nint CreateComposedView(nint display)
    {
        nint view = WpeGObject.NewWithDisplay(_viewType, display);
        WpeGObject.SetData(view, _composedOwner, WpeGObject.GetData(display, _composedOwner));
        return view;
    }

    [UnmanagedCallersOnly]
    private static nint CreateComposedToplevel(nint display, uint maxViews) =>
        WpeGObject.NewWithDisplay(WpeNative.HeadlessToplevelType(), display);

    [UnmanagedCallersOnly]
    private static nint GetEglDisplay(nint display, nint* error) => ComposedOwner(display) is { } owner
        ? WpeNative.EglDisplay(owner._renderDisplay, error) : 0;

    [UnmanagedCallersOnly]
    private static nint GetDrmDevice(nint display) => ComposedOwner(display) is { } owner
        ? WpeNative.DrmDevice(owner._renderDisplay) : 0;

    private static WpeWebView? ComposedOwner(nint instance)
    {
        nint data = WpeGObject.GetData(instance, _composedOwner);
        return data != 0 ? Owner(data) : null;
    }

    [UnmanagedCallersOnly]
    private static int QueueBuffer(nint view, nint buffer, nint damage, uint damageCount, nint* error)
    {
        if (ComposedOwner(view) is not { _closed: false } owner) { return 0; }
        try
        {
            owner._nativeFrames.Enqueue(new(view, WpeGObject.Ref(buffer), owner.CurrentFrameOrigin));
            owner.ScheduleNativeFrame();
            return 1;
        }
        catch (Exception unexpected) when (owner.HaveReported(unexpected)) { return 0; }
    }

    private void ScheduleNativeFrame()
    {
        if (_frameSource != 0) { return; }
        long until = Math.Max(0, _lastFrame + _frameIntervalUs - WpeGObject.MonotonicMicroseconds());
        uint milliseconds = (uint)((until + 999) / 1000);
        _frameSource = WpeGObject.ScheduleTimeout(0, milliseconds,
            (nint)(delegate* unmanaged<nint, int>)&DispatchNativeFrame, GCHandle.ToIntPtr(_callbacks), 0);
    }

    [UnmanagedCallersOnly]
    private static int DispatchNativeFrame(nint data)
    {
        var owner = Owner(data);
        owner._frameSource = 0;
        owner._lastFrame = WpeGObject.MonotonicMicroseconds();
        try { owner.AcknowledgeNativeFrames(); }
        catch (Exception error) when (owner.HaveReported(error)) { }
        return 0;
    }

    private void AcknowledgeNativeFrames()
    {
        for (int remaining = _nativeFrames.Count; remaining > 0; --remaining)
        {
            var (view, buffer, origin) = _nativeFrames.Dequeue();
            try
            {
                if (origin == CurrentFrameOrigin) { ReceiveBuffer(buffer, origin); }
            }
            catch (Exception error) when (HaveReported(error)) { }
            finally
            {
                // Even a stale frame must retire the engine's render and reuse credits.
                try { WpeNative.FrameRendered(view, buffer); }
                finally
                {
                    try { WpeNative.FrameReleased(view, buffer); }
                    finally { WpeGObject.Unref(buffer); }
                }
            }
        }
    }

    private void RetireComposition()
    {
        if (_frameSource != 0)
        {
            _ = WpeGObject.RemoveSource(_frameSource);
            _frameSource = 0;
        }
        AcknowledgeNativeFrames();
        if (_view != 0) { WpeGObject.SetData(_view, _composedOwner, 0); }
        if (_display != 0) { WpeGObject.SetData(_display, _composedOwner, 0); }
    }

    private void ReportCursor(Cursor? cursor)
    {
        if (_pointer is not null && _placement.AcceptsInput) { site.PublishCursor(_placement.Attachment, cursor); }
    }

    [UnmanagedCallersOnly]
    private static void NamedCursor(nint view, nint name)
    {
        if (ComposedOwner(view) is not { } owner) { return; }
        try { owner.ReportCursor(CursorFor(WpeGObject.Text(name))); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    [UnmanagedCallersOnly]
    private static void ImageCursor(nint view, nint pixels, uint width, uint height, uint stride, uint hotspotX, uint hotspotY)
    {
        if (ComposedOwner(view) is not { } owner) { return; }
        try { owner.ReportImageCursor(pixels, width, height, stride, hotspotX, hotspotY); }
        catch (Exception error) when (owner.HaveReported(error)) { }
    }

    private void ReportImageCursor(nint pixels, uint width, uint height, uint stride, uint hotspotX, uint hotspotY)
    {
        if (_pointer is null || width == 0 || height == 0 || hotspotX >= width || hotspotY >= height || (ulong)width * 4 > stride)
        {
            return;
        }
        byte* data = WpeGObject.BytesData(pixels, out nuint length);
        ulong required = (ulong)stride * height;
        if (data is null || required > length || required > (ulong)Array.MaxLength) { return; }
        using var image = new Drawing.Bitmap((int)width, (int)height);
        var source = new ReadOnlySpan<byte>(data, (int)required);
        for (int row = 0; row < image.Height; ++row)
        {
            source.Slice(row * (int)stride, image.Stride).CopyTo(image.WritablePixels.Slice(row * image.Stride, image.Stride));
        }
        ReportCursor(Cursor.FromBitmap(image, new(width / _scale, height / _scale), new(hotspotX / _scale, hotspotY / _scale)));
    }

    private static Cursor CursorFor(string? name) => name switch
    {
        "text" => Cursor.IBeam,
        "vertical-text" => Cursor.VerticalText,
        "pointer" => Cursor.Hand,
        "crosshair" => Cursor.Crosshair,
        "cell" => Cursor.Cell,
        "wait" => Cursor.Wait,
        "progress" => Cursor.Progress,
        "help" => Cursor.Help,
        "all-scroll" or "move" => Cursor.Move,
        "grab" => Cursor.Grab,
        "grabbing" => Cursor.Grabbing,
        "copy" => Cursor.Copy,
        "alias" => Cursor.Alias,
        "no-drop" => Cursor.NoDrop,
        "not-allowed" => Cursor.NotAllowed,
        "zoom-in" => Cursor.ZoomIn,
        "zoom-out" => Cursor.ZoomOut,
        "col-resize" or "ew-resize" => Cursor.ResizeHorizontal,
        "row-resize" or "ns-resize" => Cursor.ResizeVertical,
        "nwse-resize" => Cursor.ResizeTopLeftBottomRight,
        "nesw-resize" => Cursor.ResizeTopRightBottomLeft,
        "e-resize" => Cursor.ResizeEast,
        "w-resize" => Cursor.ResizeWest,
        "n-resize" => Cursor.ResizeNorth,
        "s-resize" => Cursor.ResizeSouth,
        "ne-resize" => Cursor.ResizeNorthEast,
        "nw-resize" => Cursor.ResizeNorthWest,
        "se-resize" => Cursor.ResizeSouthEast,
        "sw-resize" => Cursor.ResizeSouthWest,
        "none" => _hiddenCursor ??= MakeHiddenCursor(),
        _ => Cursor.Arrow,
    };

    private static Cursor MakeHiddenCursor()
    {
        using var empty = new Drawing.Bitmap(1, 1);
        return Cursor.FromBitmap(empty, new SizeF(1, 1), PointF.Empty);
    }
}
