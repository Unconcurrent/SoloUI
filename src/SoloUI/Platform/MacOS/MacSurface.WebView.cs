using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface
{
    private readonly List<MacWebViewSession> _webViews = [];
    private nint _knownResponder;
    private MacWebViewSession? _providerTarget;
    private bool _providerChange;
    private nint _selectionDirection;
    private bool _webViewCursor;

    internal nint Container => Get(NativeWindow, Selector("contentView"));

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(IWebViewSite site, WebViewOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.Cancelled, "The request was cancelled.")));
        }
        if (_disposed)
        {
            return new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.Detached, "The showing is closed.")));
        }
        return new(MacWebViewSession.Open(Platform, this, site, options));
    }

    internal void AddWebView(MacWebViewSession session) => _webViews.Add(session);

    internal void RemoveWebView(MacWebViewSession session) => _webViews.Remove(session);

    // Runs inside the transaction that publishes the SoloUI image, so the page and the SoloUI content move together.
    private void ApplyWebViewPlacements()
    {
        if (_webViews.Count == 0) { return; }
        double height = Rect(Container, Selector("bounds")).Size.Height;
        foreach (var session in _webViews) { session.ApplyPlacement(height); }
    }

    public bool TryPublishWebViewGeometry()
    {
        if (_disposed || !_shown) { return false; }
        using var pool = new MacAutoreleasePool();
        Send(_transaction, Selector("begin"));
        Send(_transaction, Selector("setDisableActions:"), (byte)1);
        ApplyWebViewPlacements();
        Send(_transaction, Selector("commit"));
        return true;
    }

    internal MacWebViewSession? WebViewAt(MacPoint location)
    {
        for (int index = _webViews.Count - 1; index >= 0; index--)
        {
            if (_webViews[index].ContainsWindowPoint(location)) { return _webViews[index]; }
        }
        return null;
    }

    internal MacWebViewSession? ResponderWebView() => Owner(Get(NativeWindow, Selector("firstResponder")));

    private MacWebViewSession? Owner(nint responder)
    {
        foreach (var session in _webViews)
        {
            if (session.Contains(responder)) { return session; }
        }
        return null;
    }

    // A provider focus change is marked so the reconcile does not report it back to the core.
    internal void MakeResponder(nint view, MacWebViewSession? target)
    {
        _providerTarget = target;
        _providerChange = true;
        _ = Boolean(NativeWindow, Selector("makeFirstResponder:"), view);
    }

    internal void NoteResponderChange(nint direction) => _selectionDirection = direction;

    // Compares the live first responder every turn: hiding or removing a view can move it without makeFirstResponder:.
    internal void ReconcileWebViewFocus()
    {
        if (_webViews.Count == 0 && _knownResponder == 0) { return; }
        nint current = Get(NativeWindow, Selector("firstResponder"));
        nint direction = _selectionDirection;
        bool provider = _providerChange;
        var expected = _providerTarget;
        _selectionDirection = 0;
        _providerChange = false;
        _providerTarget = null;
        if (current == _knownResponder) { return; }
        // A detached or disposed page is no longer listed: its owner already knows that focus left it.
        var before = Owner(_knownResponder);
        var after = Owner(current);
        _knownResponder = _webViews.Count == 0 && after is null ? 0 : current;
        if (before == after || (provider && after == expected)) { return; }
        if (before is { } left && !provider)
        {
            const nint selectingNext = 1;
            const nint selectingPrevious = 2;
            bool traversed = after is null && current == ContentView && direction is selectingNext or selectingPrevious;
            if (!traversed || !left.MoveFocusOutside(direction == selectingNext
                    ? WebViewFocusDirection.Forward : WebViewFocusDirection.Backward))
            {
                left.FocusLeft();
            }
        }
        after?.FocusEntered();
    }

    // Entering an admitted page ends SoloUI hover as if the pointer left the window, and WebKit owns the cursor.
    internal void EnterWebView(nint nativeEvent)
    {
        if (_pointerInside)
        {
            _pointerInside = false;
            Events.Pointer(new(PointerInputKind.Leave, LocalPoint(Point(nativeEvent, Selector("locationInWindow"))),
                PointerButton.None, _held, _modifiers, Platform.EventTimestamp(nativeEvent), default));
        }
        _webViewCursor = true;
    }

    internal void LeaveWebView()
    {
        if (!_webViewCursor) { return; }
        _webViewCursor = false;
        RefreshCursor();
    }

    private void DetachWebViews()
    {
        var failures = default(CleanupFailures);
        foreach (var session in _webViews.ToArray()) { failures.Capture(session, static view => view.SurfaceClosing()); }
        _knownResponder = 0;
        failures.ThrowIfAny();
    }
}
