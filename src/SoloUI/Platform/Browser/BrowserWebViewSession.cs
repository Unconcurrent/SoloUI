using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserWebViewSession : IWebViewSession
{
    private readonly IWebViewSite _site;
    private BrowserSurface? _host;
    private WebViewPlacement _placement;
    private readonly int _id;
    private bool _disposed;
    private string? _html;
    private long _request;
    private static int _nextId;

    private BrowserWebViewSession(BrowserSurface host, IWebViewSite site)
    {
        _host = host;
        _site = site;
        _id = ++_nextId;
        Create(_id, host.Id, OnFocus, MoveFocus, ReservedKey);
    }

    internal static Result<IWebViewSession, WebViewException> Open(
        BrowserSurface host, IWebViewSite site, WebViewOptions options, CancellationToken token)
    {
        if (token.IsCancellationRequested) { return new(Failure(WebViewFailure.Cancelled, "The request was cancelled.")); }
        if (host.Disposed) { return new(Failure(WebViewFailure.Detached, "The showing is closed.")); }
        if (options.DataMode != WebViewDataMode.Persistent || options.AllowPageDrops)
        {
            return new(Failure(WebViewFailure.EngineUnavailable,
                "Browser embedding supports persistent inline documents without page drops."));
        }
        return new(new BrowserWebViewSession(host, site));
    }

    public bool OwnsNativeInput => true;

    public Result<WebViewException> SetHost(IPlatformSurface? surface)
    {
        if (_disposed) { return new(Failure(WebViewFailure.Detached, "The view is closed.")); }
        if (surface is not null and not BrowserSurface)
        {
            return new(Failure(WebViewFailure.EngineUnavailable, "The document needs a browser showing."));
        }
        _host = surface as BrowserSurface;
        Attach(_id, _host?.Id ?? 0);
        return default;
    }

    public void SetPlacement(in WebViewPlacement placement) => _placement = placement;

    public void CommitPlacement()
    {
        if (_disposed) { return; }
        var p = _placement;
        var scale = p.Scale;
        Place(_id, p.Bounds.X, p.Bounds.Y, p.Bounds.Width, p.Bounds.Height,
            p.Clip.X / scale, p.Clip.Y / scale, p.Clip.Width / scale, p.Clip.Height / scale,
            _host is { Disposed: false } && p.Visible, p.AcceptsInput);
    }

    private void OnFocus(bool focused)
    {
        if (_disposed || !_placement.Visible) { return; }
        if (focused) { _site.FocusEntered(_placement.Attachment); }
        else { _site.FocusLeft(_placement.Attachment); }
    }

    private bool MoveFocus(bool backwards) => !_disposed && _placement.AcceptsInput &&
        _site.MoveFocusOutside(_placement.Attachment, backwards ? WebViewFocusDirection.Backward : WebViewFocusDirection.Forward);

    private bool ReservedKey(string name, int modifiers, bool repeat) =>
        !_disposed && _placement.AcceptsInput && Enum.TryParse<Key>(name, out var key) &&
        _site.TryReservedShortcut(_placement.Attachment, key, (KeyModifiers)modifiers, repeat);

    public void ChangeFocus(bool focused, WebViewFocusDirection direction)
    {
        if (!_disposed) { Focus(_id, focused); }
    }

    public async ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken cancellationToken)
    {
        if (_disposed) { return new(Failure(WebViewFailure.Detached, "The view is closed.")); }
        if (cancellationToken.IsCancellationRequested) { return new(Failure(WebViewFailure.Cancelled, "The request was cancelled.")); }
        if (command.Kind == WebViewCommandKind.LoadHtml) { _html = command.Html ?? string.Empty; }
        else if (command.Kind != WebViewCommandKind.Reload || _html is null)
        {
            return new(Failure(WebViewFailure.NavigationRefused,
                "Browser embedding accepts inline documents; external navigation is unavailable."));
        }
        long request = ++_request;
        _site.PublishNavigation(new(null, true, false, false));
        BrowserInterop.RetireWebResources(_id);
        bool resources = _site.Resources is { HasLinks: true };
        if (resources) { BrowserInterop.ResourceSites.Add(_id, _site); }
        string title;
        try { title = await Load(_id, _html ?? string.Empty, resources); }
        catch (JSException error)
        {
            if (request == _request) { BrowserInterop.RetireWebResources(_id); }
            return new(Failure(WebViewFailure.ProviderFailure, error.Message));
        }
        if (_disposed) { return new(Failure(WebViewFailure.Detached, "The view is closed.")); }
        if (request != _request || cancellationToken.IsCancellationRequested)
        {
            return new(Failure(WebViewFailure.Cancelled, "The request was cancelled or superseded."));
        }
        _site.PublishNavigation(new(null, false, false, false, title));
        return default;
    }

    public ValueTask<Result<string?, WebViewException>> ExecuteScriptAsync(string source, CancellationToken cancellationToken)
    {
        if (_disposed) { return new(new Result<string?, WebViewException>(Failure(WebViewFailure.Detached, "The view is closed."))); }
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<string?, WebViewException>(Failure(WebViewFailure.Cancelled, "The request was cancelled.")));
        }
        using var result = Script(_id, source);
        return new(result.GetPropertyAsBoolean("success")
            ? new Result<string?, WebViewException>(result.GetPropertyAsString("value"))
            : new Result<string?, WebViewException>(Failure(WebViewFailure.ProviderFailure,
                result.GetPropertyAsString("error") ?? "The document is not ready.")));
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        BrowserInterop.RetireWebResources(_id);
        Retire(_id);
        _host = null;
    }

    private static WebViewException Failure(WebViewFailure reason, string message) => new(reason, message);
    [JSImport("webCreate", "soloui-browser")]
    private static partial void Create(int id, int surface,
        [JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> focus,
        [JSMarshalAs<JSType.Function<JSType.Boolean, JSType.Boolean>>] Func<bool, bool> moveFocus,
        [JSMarshalAs<JSType.Function<JSType.String, JSType.Number, JSType.Boolean, JSType.Boolean>>]
        Func<string, int, bool, bool> reservedKey);
    [JSImport("webAttach", "soloui-browser")] private static partial void Attach(int id, int surface);
    [JSImport("webPlace", "soloui-browser")]
    private static partial void Place(int id, float x, float y, float width, float height,
        float clipX, float clipY, float clipWidth, float clipHeight, bool visible, bool input);
    [JSImport("webLoad", "soloui-browser")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    private static partial Task<string> Load(int id, string html, bool resources);
    [JSImport("webScript", "soloui-browser")] private static partial JSObject Script(int id, string source);
    [JSImport("webFocus", "soloui-browser")] private static partial void Focus(int id, bool focused);
    [JSImport("webRetire", "soloui-browser")] private static partial void Retire(int id);
}
