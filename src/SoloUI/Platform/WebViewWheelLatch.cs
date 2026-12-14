namespace SoloUI.Platform;

internal enum WebViewWheelRoute
{
    // No gesture is latched and no admitted page is under the pointer: the ordinary SoloUI route.
    Ordinary,
    // The page under the pointer, or the page that owns the gesture, receives the event natively.
    Page,
    // The gesture began over SoloUI and stays there, also over a page.
    SoloUI,
    // The gesture belongs to a page but the pointer has left it.
    Drop,
}

// A scroll gesture belongs to the target under the pointer at its first phased event until it and its momentum end.
// Phases are AppKit's: began 1, ended 8, cancelled 16, may begin 32; a mouse wheel has neither phase.
internal sealed class WebViewWheelLatch<TPage> where TPage : class
{
    private const nuint _began = 1, _ended = 8, _cancelled = 16, _mayBegin = 32;
    private TPage? _page;
    private bool _active;
    private bool _awaitingMomentum;

    // The page argument is the admitted page under the pointer, or null over SoloUI.
    internal (WebViewWheelRoute Route, TPage? Page) Route(nuint phase, nuint momentum, TPage? under)
    {
        if ((phase & (_mayBegin | _began)) != 0)
        {
            _active = true;
            _page = under;
            _awaitingMomentum = false;
        }
        else if (_active && _awaitingMomentum)
        {
            // After the fingers lift, only a momentum phase continues the gesture.
            if ((momentum & _began) != 0) { _awaitingMomentum = false; }
            else { _active = false; }
        }
        else if (phase == 0 && momentum == 0)
        {
            _active = false;
        }

        if (!_active) { return under is null ? (WebViewWheelRoute.Ordinary, null) : (WebViewWheelRoute.Page, under); }
        var route = _page is null ? (WebViewWheelRoute.SoloUI, (TPage?)null)
            : ReferenceEquals(under, _page) ? (WebViewWheelRoute.Page, _page) : (WebViewWheelRoute.Drop, null);
        if ((phase & _cancelled) != 0 || (momentum & (_ended | _cancelled)) != 0) { _active = false; }
        else if ((phase & _ended) != 0) { _awaitingMomentum = true; }
        return route;
    }

    internal void Clear() => _active = false;

    // A retired page cannot own a gesture any longer.
    internal void Forget(TPage page)
    {
        if (ReferenceEquals(_page, page)) { _active = false; }
    }
}
