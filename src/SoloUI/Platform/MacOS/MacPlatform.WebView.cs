using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed unsafe partial class MacPlatform
{
    private const int _keyDown = 10;
    private const int _keyUp = 11;
    private const int _flagsChanged = 12;
    private const int _scrollWheel = 22;
    private const ushort _tabKeyCode = 48;
    private readonly List<MacWebViewSession> _webViews = [];
    private readonly List<(nint Host, nint WebView, nint Delegate)> _retiredWebViews = [];
    private readonly Dictionary<ushort, KeyRoute> _keyRoutes = [];
    private WebViewRoute? _pressRoute;
    private MacWebViewSession? _pressWebView;
    private readonly WebViewWheelLatch<MacWebViewSession> _wheel = new();

    private enum WebViewRoute { Ordinary, NativeOnly, SoloUIOnly, Both, Done }

    private enum KeyTarget { Claimed, Engine }

    private readonly record struct KeyRoute(KeyTarget Target, MacWebViewSession? Session);

    internal void AddWebView(MacWebViewSession session)
    {
        _webViews.Add(session);
    }

    internal void RetireWebView(MacWebViewSession session, nint host, nint webView, nint engineDelegate)
    {
        _webViews.Remove(session);
        if (_pressWebView == session) { _pressWebView = null; }
        _wheel.Forget(session);
        // A disposed page closes only a menu it opened; any other open menu belongs to someone else.
        if (_trackedMenu != 0 && _trackedMenuPage == session) { Send(_trackedMenu, Selector("cancelTracking")); }
        _retiredWebViews.Add((host, webView, engineDelegate));
        Wake();
    }

    private bool HasWebViewWork
    {
        get
        {
            if (_retiredWebViews.Count != 0 && _menuTracking == 0) { return true; }
            foreach (var session in _webViews)
            {
                if (session.HasNotices) { return true; }
            }
            return false;
        }
    }

    // Runs at the top of a dispatcher turn, when no WebKit or AppKit frame of a retired view can be on the stack.
    private void ReleaseRetiredWebViews()
    {
        if (_retiredWebViews.Count == 0 || Volatile.Read(ref _menuTracking) != 0) { return; }
        var retired = _retiredWebViews.ToArray();
        _retiredWebViews.Clear();
        foreach (var (host, webView, engineDelegate) in retired)
        {
            Send(host, Selector("removeFromSuperview"));
            Send(webView, Selector("release"));
            Send(host, Selector("release"));
            Send(engineDelegate, Selector("release"));
        }
    }

    private void DeliverWebViews()
    {
        if (_webViews.Count == 0 && _keyRoutes.Count == 0) { return; }
        foreach (var session in _webViews.ToArray()) { session.Deliver(); }
        foreach (var surface in _surfaces) { surface.ReconcileWebViewFocus(); }
    }

    internal void ResponderChanged(nint window, nint direction)
    {
        Find(window)?.NoteResponderChange(direction);
        Wake();
    }

    private WebViewRoute RouteWebViewInput(MacSurface? surface, nint nativeEvent, int type)
    {
        if (type is _keyDown or _keyUp or _flagsChanged) { return RouteKey(surface, nativeEvent, type); }
        if (surface is null) { return WebViewRoute.Ordinary; }
        if (type == _scrollWheel) { return RouteWheel(surface, nativeEvent); }
        return type is >= 1 and <= 7 or >= 25 and <= 27 ? RoutePointer(surface, nativeEvent, type) : WebViewRoute.Ordinary;
    }

    private WebViewRoute RouteKey(MacSurface? surface, nint nativeEvent, int type)
    {
        ushort code = (ushort)Get(nativeEvent, Selector("keyCode"));
        if (type == _keyUp)
        {
            if (!_keyRoutes.Remove(code, out var route)) { return WebViewRoute.Ordinary; }
            if (route.Target == KeyTarget.Claimed || route.Session is not { } held) { return WebViewRoute.Done; }
            if (surface?.ResponderWebView() == held) { return WebViewRoute.NativeOnly; }
            // Focus moved away: the key-up still belongs to the page that received its key-down.
            held.SendKeyUp(nativeEvent);
            return WebViewRoute.Done;
        }
        if (surface?.ResponderWebView() is not { } session) { return WebViewRoute.Ordinary; }
        if (!session.AcceptsNativeInput())
        {
            session.ResignResponder();
            return WebViewRoute.Ordinary;
        }
        if (type == _flagsChanged) { return WebViewRoute.Both; }

        var key = surface.ReadKey(nativeEvent, down: true);
        bool control = (key.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) == KeyModifiers.Control;
        if (code == _tabKeyCode && control)
        {
            _keyRoutes[code] = new(KeyTarget.Claimed, null);
            _ = session.MoveFocusOutside((key.Modifiers & KeyModifiers.Shift) != 0
                ? WebViewFocusDirection.Backward : WebViewFocusDirection.Forward);
            return WebViewRoute.Done;
        }
        if (session.TryReservedShortcut(key))
        {
            _keyRoutes[code] = new(KeyTarget.Claimed, null);
            return WebViewRoute.Done;
        }
        _keyRoutes[code] = new(KeyTarget.Engine, session);
        return WebViewRoute.NativeOnly;
    }

    // A press decides where its drags and its release go. AppKit loops such as a context menu or a window drag can take
    // the release, so a held route also ends as soon as an event arrives with no button held, and moves never follow it.
    private WebViewRoute RoutePointer(MacSurface surface, nint nativeEvent, int type)
    {
        bool press = type is 1 or 3 or 25;
        bool release = type is 2 or 4 or 26;
        bool drag = type is 6 or 7 or 27;
        if (!press && _pressRoute is { } held)
        {
            bool buttonsHeld = Get(Class("NSEvent"), Selector("pressedMouseButtons")) != 0;
            if (!buttonsHeld)
            {
                _pressRoute = null;
                _pressWebView = null;
            }
            if (release || (drag && buttonsHeld)) { return held; }
        }
        if (_webViews.Count == 0) { return WebViewRoute.Ordinary; }

        var hit = surface.WebViewAt(Point(nativeEvent, Selector("locationInWindow")));
        var route = WebViewRoute.Ordinary;
        if (hit is not null && hit.AcceptsNativeInput())
        {
            route = WebViewRoute.NativeOnly;
            surface.EnterWebView(nativeEvent);
        }
        else
        {
            if (hit is not null) { route = WebViewRoute.SoloUIOnly; }
            surface.LeaveWebView();
        }
        if (press)
        {
            _pressRoute = route;
            _pressWebView = route == WebViewRoute.NativeOnly ? hit : null;
        }
        return route;
    }

    // Without a web view the wheel keeps its ordinary route through AppKit and SoloUI.
    private WebViewRoute RouteWheel(MacSurface surface, nint nativeEvent)
    {
        if (_webViews.Count == 0)
        {
            _wheel.Clear();
            return WebViewRoute.Ordinary;
        }
        var under = surface.WebViewAt(Point(nativeEvent, Selector("locationInWindow")));
        if (under is not null && !under.AcceptsNativeInput()) { under = null; }
        var (route, _) = _wheel.Route((nuint)Get(nativeEvent, Selector("phase")), (nuint)Get(nativeEvent, Selector("momentumPhase")),
            under);
        return route switch
        {
            WebViewWheelRoute.Page => WebViewRoute.NativeOnly,
            WebViewWheelRoute.SoloUI => WebViewRoute.SoloUIOnly,
            WebViewWheelRoute.Drop => WebViewRoute.Done,
            _ => WebViewRoute.Ordinary,
        };
    }
}
