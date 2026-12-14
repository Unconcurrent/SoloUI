using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WpeWebView(IWebViewSite site, WpeWebRuntime runtime) : IWebViewSession
{
    private readonly List<(nint Instance, nuint Handler)> _signals = [];
    private GCHandle _callbacks;
    private nint _display;
    private nint _web;
    private nint _view;
    private nint _toplevel;
    private WebViewPlacement _placement;
    private WebViewPlacement _staged;
    private IPlatformSurface? _host;
    private FrameImage? _image;
    private Drawing.Bitmap? _spareImage;
    private Size _viewport;
    private float _scale = 1;
    private bool _focused;
    private bool _closed;

    internal static ValueTask<Result<IWebViewSession, WebViewException>> Open(IWpeWebViewHost surface, IWebViewSite site,
        WebViewOptions options, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) { return new(new Result<IWebViewSession, WebViewException>(Cancelled())); }
        if (surface.IsWebViewHostClosed)
        {
            return new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.Detached, "The showing is closed.")));
        }
        if (!WpeNative.IsAvailable())
        {
            return new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.EngineUnavailable,
                    "An installed WPE WebKit 2.54 or newer with WPEPlatform is required.")));
        }

        var session = new WpeWebView(site, surface.WebRuntime);
        bool opened = false;
        try
        {
            session._host = surface;
            var result = session.Initialize(options);
            if (!result.IsSuccess) { return new(new Result<IWebViewSession, WebViewException>(result.Error)); }
            opened = true;
            return new(new Result<IWebViewSession, WebViewException>(session));
        }
        finally
        {
            if (!opened) { session.Dispose(); }
        }
    }

    public Result<WebViewException> SetHost(IPlatformSurface? surface)
    {
        if (_closed || (surface is not null && !OwnsHost(surface)))
        {
            return new(new WebViewException(WebViewFailure.Detached, "The web view cannot attach to this showing."));
        }
        if (ReferenceEquals(_host, surface)) { return default; }
        if (_host is not null) { RetireInputAndRequests(); }
        DropImage();
        _host = surface;
        _placement = default;
        if (_view != 0) { WpeNative.SetVisible(_view, 0); }
        return default;
    }

    private bool OwnsHost(IPlatformSurface surface) =>
        surface is IWpeWebViewHost { IsWebViewHostClosed: false } host && ReferenceEquals(host.WebRuntime, runtime);

    private Result<WebViewException> Initialize(WebViewOptions options)
    {
        if (!runtime.Poll.TryStart()) { return new(Failure("The GLib main context is unavailable to the SoloUI dispatcher.")); }

        _callbacks = GCHandle.Alloc(this);
        if (!CreateComposedDisplay()) { return new(Failure("WPE could not create the composed display.")); }
        int connected = WpeNative.ConnectDisplay(_display, out nint displayError);
        string? message = WpeGObject.TakeError(displayError);
        if (connected == 0) { return new(Failure(message ?? "WPE could not connect the composed display.")); }

        _web = CreateView(options.DataMode);
        if (_web == 0) { return new(Failure("WPE could not create a web view.")); }
        ConnectResources();
        _view = WpeNative.GetView(_web);
        _toplevel = WpeNative.NewToplevel(_display, 1);
        if (_view == 0 || _toplevel == 0) { return new(Failure("WPE could not attach the web view to its display.")); }

        InitializeInputMethod();
        if (!InstallInputBridge()) { return new(Failure("WPE could not connect its input bridge.")); }
        Connect(_view, "notify::has-focus", (nint)(delegate* unmanaged<nint, nint, nint, void>)&NativeFocusIn);
        ConnectRequests();
        ConnectOptionMenu();
        // A newly created headless toplevel is active before it has any views. Explicitly publish activity after attachment.
        WpeNative.SetToplevelState(_toplevel, 0);
        WpeNative.SetToplevel(_view, _toplevel);
        WpeNative.SetVisible(_view, 0);
        return default;
    }

    private nint CreateView(WebViewDataMode mode)
    {
        nint network = runtime.CreateNetworkReference(mode);
        if (network == 0) { return 0; }

        // Both properties are public GObject construct properties of object type.
        const nuint objectType = 20 << 2;
        WpeGObject.Value* properties = stackalloc WpeGObject.Value[2];
        properties[0] = default;
        properties[1] = default;
        _ = WpeGObject.InitValue(properties, objectType);
        _ = WpeGObject.InitValue(properties + 1, objectType);
        try
        {
            WpeGObject.SetObject(properties, _display);
            WpeGObject.SetObject(properties + 1, network);
            fixed (byte* displayName = "display\0"u8, networkName = "network-session\0"u8)
            {
                nint* names = stackalloc nint[2] { (nint)displayName, (nint)networkName };
                return WpeGObject.New(WpeNative.WebViewType(), 2, names, properties);
            }
        }
        finally
        {
            WpeGObject.UnsetValue(properties + 1);
            WpeGObject.UnsetValue(properties);
            WpeGObject.Unref(network);
        }
    }

    public void SetPlacement(in WebViewPlacement placement) => _staged = placement;

    public void CommitPlacement()
    {
        if (_closed || _host is null) { return; }
        var before = _placement;
        _placement = _staged;
        if (before.Attachment != _placement.Attachment || !_placement.AcceptsInput)
        {
            ChangeFocus(false, WebViewFocusDirection.Programmatic);
        }
        if (before.Attachment != _placement.Attachment) { RetireAttachmentRequests(); }
        if (before.Attachment != _placement.Attachment || before.ViewportRevision != _placement.ViewportRevision) { DropImage(); }
        if (before.Visible != _placement.Visible) { WpeNative.SetVisible(_view, _placement.Visible ? 1 : 0); }
        if (!_placement.Visible) { return; }

        var viewport = new Size(Math.Max(1, (int)MathF.Round(_placement.Bounds.Width)),
            Math.Max(1, (int)MathF.Round(_placement.Bounds.Height)));
        if (viewport != _viewport || _scale != _placement.Scale)
        {
            DropImage();
            _viewport = viewport;
            _scale = _placement.Scale;
            WpeNative.Scale(_toplevel, _scale);
            _ = WpeNative.Resize(_toplevel, viewport.Width, viewport.Height);
        }
        else if (!before.Visible)
        {
            OfferImage();
        }
    }

    public void ChangeFocus(bool focused, WebViewFocusDirection direction)
    {
        if (_view == 0 || _focused == focused) { return; }
        _focused = focused;
        if (focused)
        {
            const int active = 1 << 2;
            WpeNative.SetToplevelState(_toplevel, active);
            WpeNative.FocusIn(_view);
            EnterPage(direction);
        }
        else
        {
            CancelKeyGestures();
            CancelPointerGesture();
            FinishOption(null);
            WpeNative.FocusOut(_view);
            WpeNative.SetToplevelState(_toplevel, 0);
        }
    }

    private void RetireInputAndRequests()
    {
        ChangeFocus(false, WebViewFocusDirection.Programmatic);
        CancelKeyGestures();
        CancelPointerGesture();
        RetireAttachmentRequests();
    }

    public void Dispose()
    {
        if (_closed) { return; }
        _closed = true;
        var failures = default(CleanupFailures);
        failures.Capture(this, static current => current.CancelDocumentRequests());
        failures.Capture(this, static current => current.RetireInputAndRequests());
        failures.Capture(_navigationRequests, static pending => pending.CancelAll());
        failures.Capture(this, static current => current.CancelScripts());
        failures.Capture(this, static current => current.RetireComposition());
        DropImage();
        _spareImage?.Dispose();
        _spareImage = null;
        foreach (var (instance, handler) in _signals) { WpeGObject.Disconnect(instance, handler); }
        _signals.Clear();
        if (_web != 0)
        {
            WpeGObject.SetData(_web, _resourceOwner, 0);
            WpeNative.StopLoading(_web);
        }
        RetireInputMethod();
        if (_view != 0) { WpeNative.SetToplevel(_view, 0); }
        Unref(ref _web);
        Unref(ref _toplevel);
        Unref(ref _display);
        Unref(ref _renderDisplay);
        _view = 0;
        _host = null;
        if (_callbacks.IsAllocated) { _callbacks.Free(); }
        failures.ThrowIfAny();
    }

    private static void Unref(ref nint instance)
    {
        if (instance == 0) { return; }
        WpeGObject.Unref(instance);
        instance = 0;
    }

    private void Connect(nint instance, string signal, nint callback)
    {
        nuint handler = WpeGObject.Connect(instance, signal, callback, GCHandle.ToIntPtr(_callbacks), 0, 0);
        _signals.Add((instance, handler));
    }

    private void DropImage()
    {
        _image?.Release();
        _image = null;
    }

    private void OfferImage()
    {
        if (_image is { } image && _placement.Visible && image.Origin == CurrentFrameOrigin)
        {
            site.PublishFrame(image.Lease());
        }
    }

    private void ReceiveBuffer(nint buffer, FrameOrigin origin)
    {
        if (_closed || _host is null || _viewport.IsEmpty) { return; }
        int width = WpeNative.BufferWidth(buffer);
        int height = WpeNative.BufferHeight(buffer);
        // WebKit scales its integer compositor viewport by truncating the positive float dimensions.
        if (width != (int)(_viewport.Width * _scale) || height != (int)(_viewport.Height * _scale)) { return; }
        nint pixels = WpeNative.ImportPixels(buffer, out nint error);
        string? message = WpeGObject.TakeError(error);
        if (pixels == 0)
        {
            Queue(() => site.PublishFailure(Failure(message ?? "WPE did not provide a readable frame.")));
            return;
        }

        byte* data = WpeGObject.BytesData(pixels, out nuint length);
        int required = Drawing.Bitmap.GetPixelLength(width, height);
        if (data is null || length != (nuint)required) { return; }
        var bitmap = TakeImage(width, height);
        new ReadOnlySpan<byte>(data, required).CopyTo(bitmap.WritablePixels);
        DropImage();
        _image = new(this, bitmap, origin);
        OfferImage();
    }

    private Drawing.Bitmap TakeImage(int width, int height)
    {
        if (_spareImage is not { } spare) { return new(width, height); }
        _spareImage = null;
        if (spare.Width == width && spare.Height == height) { return spare; }
        spare.Dispose();
        return new(width, height);
    }

    private void RecycleImage(Drawing.Bitmap bitmap)
    {
        if (_closed || _spareImage is not null) { bitmap.Dispose(); }
        else { _spareImage = bitmap; }
    }

    private static WpeWebView Owner(nint data) => (WpeWebView?)GCHandle.FromIntPtr(data).Target
        ?? throw new InvalidOperationException("The WPE callback no longer has a view.");

    private void Queue(Action action) => site.Application.Posts.Post(new PostedWork(() =>
    {
        if (!_closed) { action(); }
    }));

    private void ReportCallbackFailure(Exception error) =>
        site.Application.Posts.Post(new PostedWork(ExceptionDispatchInfo.Capture(error).Throw));

    // A managed fault must cross the application's dispatch boundary, never the native signal stack.
    private bool HaveReported(Exception error)
    {
        ReportCallbackFailure(error);
        return true;
    }

    [UnmanagedCallersOnly]
    private static void NativeFocusIn(nint view, nint property, nint data)
    {
        // The headless platform initially focuses every new view. SoloUI grants the actual focus.
        if (!Owner(data)._focused && WpeNative.HasFocus(view) != 0) { WpeNative.FocusOut(view); }
    }

    private static WebViewException Failure(string message) => new(WebViewFailure.ProviderFailure, message);
    private static WebViewException Cancelled() => new(WebViewFailure.Cancelled, "The request was cancelled.");

    private sealed class FrameImage(WpeWebView owner, Drawing.Bitmap bitmap, FrameOrigin origin)
    {
        private int _references = 1;
        internal FrameOrigin Origin => origin;
        internal void Release() { if (--_references == 0) { owner.RecycleImage(bitmap); } }

        internal FrameLease Lease()
        {
            ++_references;
            return new FrameLease(this, bitmap, origin.Attachment, origin.Revision);
        }
    }

    private sealed class FrameLease(FrameImage image, Drawing.Bitmap bitmap, long attachment, long viewportRevision) : IWebViewFrame
    {
        private FrameImage? _owner = image;
        public long Attachment => attachment;
        public long ViewportRevision => viewportRevision;
        public Drawing.Bitmap Image => bitmap;
        public ReadOnlyMemory<Rectangle> Damage => default;
        public void Dispose()
        {
            _owner?.Release();
            _owner = null;
        }
    }
}
