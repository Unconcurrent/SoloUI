using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

// One system WKWebView in a clipped host view beside the SoloUI view. The session keeps the page across hide and moves.
internal sealed partial class MacWebViewSession : IWebViewSession
{
    private static readonly string[] _observedKeys = ["URL", "loading", "canGoBack", "canGoForward", "title"];
    private readonly MacPlatform _platform;
    private readonly IWebViewSite _site;
    private readonly nint _webView;
    private readonly nint _host;
    private readonly nint _delegate;
    private readonly WebViewPlacementStage _stage = new();
    private readonly WebViewPendingRequests _requests = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<Action> _notices = [];
    private MacSurface? _surface;
    private long _attachment;
    private bool _navigationChanged;
    private WebViewException? _navigationFailure;
    private bool _disposed;

    private MacWebViewSession(MacPlatform platform, IWebViewSite site, nint webView, nint host, nint engineDelegate)
    {
        _platform = platform;
        _site = site;
        _webView = webView;
        _host = host;
        _delegate = engineDelegate;
    }

    internal nint WebView => _webView;

    // AppKit delivers input to the page directly; the control never routes SoloUI input to it.
    public bool OwnsNativeInput => true;
    internal bool HasNotices => _notices.Count != 0 || _navigationChanged;

    internal static Result<IWebViewSession, WebViewException> Open(MacPlatform platform, MacSurface surface, IWebViewSite site,
        WebViewOptions options)
    {
        var loaded = MacWebKit.Load();
        if (!loaded.IsSuccess) { return new(loaded.Error); }
        if (!MacWebViewClasses.EnsureRegistered())
        {
            return new(new WebViewException(WebViewFailure.EngineUnavailable, "AppKit could not register the web view classes."));
        }

        using var pool = new MacAutoreleasePool();
        nint configuration = Get(Get(Class("WKWebViewConfiguration"), Selector("alloc")), Selector("init"));
        nint store = Get(Class("WKWebsiteDataStore"),
            Selector(options.DataMode == WebViewDataMode.Ephemeral ? "nonPersistentDataStore" : "defaultDataStore"));
        if (configuration == 0 || store == 0)
        {
            Send(configuration, Selector("release"));
            return new(new WebViewException(WebViewFailure.ProviderFailure, "WebKit refused the web view configuration."));
        }
        Send(configuration, Selector("setWebsiteDataStore:"), store);
        nint engineDelegate = Get(Get(MacWebViewClasses.DelegateClass, Selector("alloc")), Selector("init"));
        using var scheme = new MacString(WebResourceTable.Scheme);
        if (engineDelegate != 0) { Send(configuration, Selector("setURLSchemeHandler:forURLScheme:"), engineDelegate, scheme.Handle); }
        nint webView = CreateWebView(Get(Class("WKWebView"), Selector("alloc")), Selector("initWithFrame:configuration:"),
            default, configuration);
        Send(configuration, Selector("release"));
        nint host = Get(Get(MacWebViewClasses.HostClass, Selector("alloc")), Selector("initWithFrame:"), default(MacRect));
        if (webView == 0 || host == 0 || engineDelegate == 0)
        {
            Send(webView, Selector("release"));
            Send(host, Selector("release"));
            Send(engineDelegate, Selector("release"));
            return new(new WebViewException(WebViewFailure.ProviderFailure, "WebKit could not create the web view."));
        }

        Send(host, Selector("setWantsLayer:"), (byte)1);
        Send(host, Selector("setClipsToBounds:"), (byte)1);
        Send(host, Selector("setHidden:"), (byte)1);
        // The host keeps its distance from the top while the window resizes between publishes.
        const nint flexibleBottomMargin = 8;
        Send(host, Selector("setAutoresizingMask:"), flexibleBottomMargin);
        Send(host, Selector("addSubview:"), webView);
        Send(webView, Selector("setNavigationDelegate:"), engineDelegate);
        Send(webView, Selector("setUIDelegate:"), engineDelegate);
        if (!options.AllowPageDrops) { Send(webView, Selector("unregisterDraggedTypes")); }
        foreach (var key in _observedKeys)
        {
            using var path = new MacString(key);
            const nint newValue = 1;
            Send(webView, Selector("addObserver:forKeyPath:options:context:"), engineDelegate, path.Handle, newValue, (nint)0);
        }

        var session = new MacWebViewSession(platform, site, webView, host, engineDelegate);
        MacWebViewClasses.Map(engineDelegate, session);
        MacWebViewClasses.Map(host, session);
        platform.AddWebView(session);
        var attached = session.SetHost(surface);
        if (!attached.IsSuccess)
        {
            session.Dispose();
            return new(attached.Error);
        }
        return new(session);
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint CreateWebView(nint receiver, nint selector, MacRect frame, nint configuration);

    public Result<WebViewException> SetHost(IPlatformSurface? surface)
    {
        if (_disposed) { return new(new WebViewException(WebViewFailure.Detached, "The web view was disposed.")); }
        if (surface is null)
        {
            Detach();
            return default;
        }
        if (surface is not MacSurface target || !_platform.IsLive(target))
        {
            return new(new WebViewException(WebViewFailure.Detached, "The showing has no live AppKit window."));
        }
        if (target == _surface) { return default; }

        using var pool = new MacAutoreleasePool();
        Detach();
        const nint above = 1;
        Send(target.Container, Selector("addSubview:positioned:relativeTo:"), _host, above, (nint)0);
        Send(_webView, Selector("setNextKeyView:"), target.View);
        _surface = target;
        target.AddWebView(this);
        return default;
    }

    // A detached page stays alive. AppKit moves a first responder that leaves the window, and focus observation reports it.
    private void Detach()
    {
        if (_surface is not { } surface) { return; }
        using var pool = new MacAutoreleasePool();
        if (HoldsResponder) { surface.MakeResponder(surface.View, null); }
        Send(_host, Selector("setHidden:"), (byte)1);
        Send(_host, Selector("removeFromSuperview"));
        surface.RemoveWebView(this);
        _surface = null;
        _stage.Clear();
    }

    internal void SurfaceClosing() => Detach();

    public void SetPlacement(in WebViewPlacement placement)
    {
        if (_disposed || _surface is not { } surface) { return; }
        if (placement.Attachment > _attachment) { _attachment = placement.Attachment; }
        _stage.Stage(placement);
        if (!placement.AcceptsInput && HoldsResponder) { surface.MakeResponder(surface.View, null); }
    }

    // Runs inside the Core Animation transaction that publishes the matching SoloUI frame.
    internal void ApplyPlacement(double contentHeight)
    {
        if (!_stage.TryTake(out var placement)) { return; }
        var clip = placement.Clip;
        double scale = placement.Scale;
        if (!placement.Visible || clip.Width <= 0 || clip.Height <= 0 || !(scale > 0))
        {
            Send(_host, Selector("setHidden:"), (byte)1);
            return;
        }
        double left = clip.X / scale, top = clip.Y / scale, width = clip.Width / scale, height = clip.Height / scale;
        var bounds = placement.BackingBounds;
        Send(_host, Selector("setFrame:"), new MacRect(left, contentHeight - top - height, width, height));
        Send(_webView, Selector("setFrame:"), new MacRect(bounds.X / scale - left, bounds.Y / scale - top,
            bounds.Width / scale, bounds.Height / scale));
        Send(_host, Selector("setHidden:"), (byte)0);
    }

    internal bool ContainsWindowPoint(MacPoint location)
    {
        if (Boolean(_host, Selector("isHiddenOrHasHiddenAncestor")) != 0) { return false; }
        var local = Point(_host, Selector("convertPoint:fromView:"), location, 0);
        var bounds = Rect(_host, Selector("bounds"));
        return local.X >= bounds.Origin.X && local.Y >= bounds.Origin.Y &&
            local.X < bounds.Origin.X + bounds.Size.Width && local.Y < bounds.Origin.Y + bounds.Size.Height;
    }

    internal bool Contains(nint responder)
    {
        if (responder == 0 || Boolean(responder, Selector("isKindOfClass:"), Class("NSView")) == 0) { return false; }
        return responder == _host || Boolean(responder, Selector("isDescendantOf:"), _host) != 0;
    }

    private bool HoldsResponder => _surface is { } surface && Contains(Get(surface.NativeWindow, Selector("firstResponder")));

    internal bool AcceptsNativeInput() => !_disposed && _site.AcceptsNativeInput(_attachment);

    public void ChangeFocus(bool focused, WebViewFocusDirection direction)
    {
        if (_disposed || _surface is not { } surface) { return; }
        using var pool = new MacAutoreleasePool();
        if (focused)
        {
            Send(surface.View, Selector("setNextKeyView:"), _webView);
            surface.MakeResponder(_webView, this);
        }
        else if (HoldsResponder)
        {
            surface.MakeResponder(surface.View, null);
        }
    }

    internal void ResignResponder()
    {
        if (_surface is { } surface && HoldsResponder) { surface.MakeResponder(surface.View, null); }
    }

    internal void FocusEntered()
    {
        if (_surface is { } surface) { Send(surface.View, Selector("setNextKeyView:"), _webView); }
        _site.FocusEntered(_attachment);
    }

    internal void FocusLeft() => _site.FocusLeft(_attachment);

    internal bool MoveFocusOutside(WebViewFocusDirection direction) => _site.MoveFocusOutside(_attachment, direction);

    internal bool TryReservedShortcut(in KeyInput key) =>
        _site.TryReservedShortcut(_attachment, key.Key, key.Modifiers, key.IsRepeat);

    internal void SendKeyUp(nint nativeEvent) => Send(_webView, Selector("keyUp:"), nativeEvent);

    public ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken cancellationToken)
    {
        if (_disposed) { return Failed(WebViewFailure.Detached, "The web view was disposed."); }
        if (cancellationToken.IsCancellationRequested) { return Failed(WebViewFailure.Cancelled, "The request was cancelled."); }
        using var pool = new MacAutoreleasePool();
        switch (command.Kind)
        {
            case WebViewCommandKind.Navigate:
                if (command.Address is not { } address) { return Failed(WebViewFailure.ProviderFailure, "Navigation needs an address."); }
                nint url = Url(address);
                if (url == 0) { return Failed(WebViewFailure.NavigationRefused, "WebKit refused the address."); }
                Send(_webView, Selector("loadRequest:"), Get(Class("NSURLRequest"), Selector("requestWithURL:"), url));
                break;
            case WebViewCommandKind.LoadHtml:
                using (var html = new MacString(command.Html ?? string.Empty))
                {
                    nint baseUrl = command.Address is { } origin ? Url(origin) : 0;
                    Send(_webView, Selector("loadHTMLString:baseURL:"), html.Handle, baseUrl);
                }
                break;
            case WebViewCommandKind.Back:
                Send(_webView, Selector("goBack"));
                break;
            case WebViewCommandKind.Forward:
                Send(_webView, Selector("goForward"));
                break;
            case WebViewCommandKind.Reload:
                Send(_webView, Selector("reload"));
                break;
            default:
                return Failed(WebViewFailure.ProviderFailure, "The web view does not know this command.");
        }
        return default;
    }

    private static ValueTask<Result<WebViewException>> Failed(WebViewFailure reason, string message) =>
        new(new Result<WebViewException>(new WebViewException(reason, message)));

    private static nint Url(Uri address)
    {
        using var text = new MacString(address.AbsoluteUri);
        return Get(Class("NSURL"), Selector("URLWithString:"), text.Handle);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        using var pool = new MacAutoreleasePool();
        var failures = default(CleanupFailures);
        failures.Capture(_lifetime, static lifetime => lifetime.Cancel());
        failures.Capture(_requests, static requests => requests.CancelAll());
        failures.Capture(this, static session => session.CancelScripts());
        _notices.Clear();
        _navigationChanged = false;
        Send(_webView, Selector("stopLoading"));
        foreach (var key in _observedKeys)
        {
            using var path = new MacString(key);
            Send(_webView, Selector("removeObserver:forKeyPath:"), _delegate, path.Handle);
        }
        Send(_webView, Selector("setNavigationDelegate:"), (nint)0);
        Send(_webView, Selector("setUIDelegate:"), (nint)0);
        if (_surface is { } surface)
        {
            if (HoldsResponder) { surface.MakeResponder(surface.View, null); }
            Send(_host, Selector("setHidden:"), (byte)1);
            surface.RemoveWebView(this);
            _surface = null;
        }
        MacWebViewClasses.Unmap(_delegate);
        MacWebViewClasses.Unmap(_host);
        // WebKit can still be on the stack (an engine menu or a callback), so the native release waits for the next turn.
        _platform.RetireWebView(this, _host, _webView, _delegate);
        _lifetime.Dispose();
        failures.ThrowIfAny();
    }
}
