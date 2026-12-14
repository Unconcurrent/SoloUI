using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI.Controls;

/// <summary>Displays an interactive document using an installed web engine.</summary>
/// <remarks>
/// A native child engine draws above the managed pixels in its effective rectangular clip. Native popups and
/// dialogs retain their ordinary order. Buffered engines participate in the surface's normal paint order.
/// A browser engine is optional. Observe <see cref="Status"/> and offer an explicit external link when appropriate.
/// </remarks>
public sealed partial class WebView : Control
{
    private readonly ValueChangeEvent<WebViewStatus> _statusChanged;
    private readonly ValueChangeEvent<WebViewNavigation> _navigationChanged;
    private readonly UIEvent<WebViewNavigationRequest> _navigationStarting;
    private readonly UIEvent<WebViewNewWindowRequest> _newWindowRequested;
    private readonly UIEvent<WebViewPageDialogRequest> _pageDialogRequested;
    private readonly WebTextInput _textInput;
    private WebViewDataMode _dataMode;
    private bool _allowPageDrops = true;
    private SurfaceRoot? _tracked;
    private Site? _site;
    private IWebViewSession? _session;
    private IWebViewFrame? _frame;
    private CancellationTokenSource? _attachmentLifetime;
    private WebViewPlacement _prepared;
    private WebViewPlacement _presented;
    private long _attachment;
    private long _viewportRevision;
    private bool _hasPresented;
    private bool _followingNativeFocus;
    private Cursor? _pageCursor;
    private string? _source;
    private WebViewCommand? _requested;
    private long _requestVersion;
    private long _submittedVersion;

    /// <summary>Gets the immutable design table for the control.</summary>
    public static new DesignTable<WebView> DesignInfo { get; } =
        DesignTable.Extend<WebView>(Control.DesignInfo, static () => new WebView())
            .Value(nameof(Source), static view => view.Source, static (view, value) => view.Source = value,
                static (WebView view, out string? value) => (value = view.Source) is not null,
                static view => view.Source = null,
                static (context, value) => value is null ? "null" : CodeWriters.StringLiteral(context, value))
            .Value(nameof(DataMode), static view => view.DataMode, static (view, value) => view.DataMode = value,
                static (WebView view, out WebViewDataMode value) => (value = view.DataMode) != WebViewDataMode.Persistent,
                static view => view.DataMode = WebViewDataMode.Persistent, static (_, value) => "SoloUI.WebViewDataMode." + value)
            .Value(nameof(AllowPageDrops), static view => view.AllowPageDrops, static (view, value) => view.AllowPageDrops = value,
                static (WebView view, out bool value) => !(value = view.AllowPageDrops),
                static view => view.AllowPageDrops = true, CodeWriters.Boolean)
            .Event<WebViewStatus>(nameof(StatusChanged), static (view, handler) => view.StatusChanged += handler,
                static (view, handler) => view.StatusChanged -= handler, isDefault: false)
            .Event<WebViewResourceError>(nameof(ResourceFailed), static (view, handler) => view.ResourceFailed += handler,
                static (view, handler) => view.ResourceFailed -= handler, isDefault: false)
            .Event<WebViewNavigation>(nameof(NavigationChanged), static (view, handler) => view.NavigationChanged += handler,
                static (view, handler) => view.NavigationChanged -= handler, isDefault: false)
            .Event<WebViewNavigationRequest>(nameof(NavigationStarting), static (view, handler) => view.NavigationStarting += handler,
                static (view, handler) => view.NavigationStarting -= handler, isDefault: false)
            .Event<WebViewNewWindowRequest>(nameof(NewWindowRequested), static (view, handler) => view.NewWindowRequested += handler,
                static (view, handler) => view.NewWindowRequested -= handler, isDefault: false)
            .Event<WebViewPageDialogRequest>(nameof(PageDialogRequested), static (view, handler) => view.PageDialogRequested += handler,
                static (view, handler) => view.PageDialogRequested -= handler, isDefault: false)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an embedded view. Its engine opens when the control first has a showing.</summary>
    public WebView()
    {
        _resources = new(ReportResourceError);
        _resourceFailed = new(this);
        _statusChanged = new(this);
        _navigationChanged = new(this);
        _navigationStarting = new(this);
        _newWindowRequested = new(this);
        _pageDialogRequested = new(this);
        _textInput = new WebTextInput(this);
        Composition.Add(_textInput, CompositionLayer.Content);
        PointerLeave += OnHostedPointerLeft;
    }

    /// <summary>Gets or sets the absolute address to open when the view has an engine.</summary>
    /// <remarks>Clearing the request keeps the current document. Use <see cref="NavigateAsync"/> to observe a navigation result.</remarks>
    public string? Source
    {
        get => _source;
        set
        {
            Uri? address = value is null ? null : new Uri(value, UriKind.Absolute);
            if (!Set(ref _source, value, Affects.None)) { return; }
            _requested = address is null ? null : new(WebViewCommandKind.Navigate, Address: address);
            ++_requestVersion;
            if (_site is { } site && _session is { }) { site.Application.Dispatcher.Post(() => SubmitRequestedAsync(site)); }
            _tracked?.RequestFrame();
        }
    }
    /// <summary>Gets whether the view has an available live engine.</summary>
    public WebViewStatus Status { get; private set; }

    /// <summary>Gets the most recent opening or provider failure.</summary>
    public WebViewException? Failure { get; private set; }

    /// <summary>Gets the engine's current document and history state.</summary>
    /// <remarks>The snapshot clears when the engine retires and stays live while the same engine is hidden or moved.</remarks>
    public WebViewNavigation Navigation { get; private set; }

    /// <summary>Gets or sets the website-data policy used the next time the engine opens.</summary>
    public WebViewDataMode DataMode
    {
        get => _dataMode;
        set
        {
            if (!Enum.IsDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            Set(ref _dataMode, value, Affects.None);
        }
    }

    /// <summary>Gets or sets whether a newly opened engine accepts drops into the page.</summary>
    public bool AllowPageDrops { get => _allowPageDrops; set => Set(ref _allowPageDrops, value, Affects.None); }

    /// <summary>Reports changes to current engine availability.</summary>
    public event UIHandler<WebViewStatus> StatusChanged { add => _statusChanged.Add(value); remove => _statusChanged.Remove(value); }

    /// <summary>Reports current navigation state and history availability.</summary>
    public event UIHandler<WebViewNavigation> NavigationChanged
    {
        add => _navigationChanged.Add(value);
        remove => _navigationChanged.Remove(value);
    }

    /// <summary>Lets the application refuse an address before it is navigated to.</summary>
    /// <remarks>Set Cancel during the handler's synchronous execution.</remarks>
    public event UIHandler<WebViewNavigationRequest> NavigationStarting
    {
        add => _navigationStarting.Add(value);
        remove => _navigationStarting.Remove(value);
    }

    /// <summary>Reports an address requested by the page for a new window. The application chooses what to open.</summary>
    public event UIHandler<WebViewNewWindowRequest> NewWindowRequested
    {
        add => _newWindowRequested.Add(value);
        remove => _newWindowRequested.Remove(value);
    }

    /// <summary>Lets the application handle a page alert, confirmation or prompt.</summary>
    /// <remarks>Leave Handled false to use the stock dialog. Custom UI should follow the supplied cancellation token.</remarks>
    public event UIHandler<WebViewPageDialogRequest> PageDialogRequested
    {
        add => _pageDialogRequested.Add(value);
        remove => _pageDialogRequested.Remove(value);
    }

    /// <summary>Navigates to an absolute address in the live view.</summary>
    /// <param name="address">An absolute address.</param>
    /// <param name="cancellationToken">Cancels the application's wait for the operation.</param>
    /// <returns>The submission result. Observe <see cref="NavigationChanged"/> for completion or refusal.</returns>
    public ValueTask<Result<WebViewException>> NavigateAsync(Uri address, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri) { throw new ArgumentException("An absolute address is required.", nameof(address)); }
        return SetDocumentAsync(new(WebViewCommandKind.Navigate, Address: address), cancellationToken);
    }

    /// <summary>Loads an inline HTML document in the live view.</summary>
    /// <param name="html">The HTML to display.</param>
    /// <param name="cancellationToken">Cancels the application's wait for the operation.</param>
    /// <returns>The provider's navigation result.</returns>
    public ValueTask<Result<WebViewException>> LoadHtmlAsync(string html, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        return SetDocumentAsync(new(WebViewCommandKind.LoadHtml, Html: html), cancellationToken);
    }

    /// <summary>Moves to the previous entry in the embedded history.</summary>
    /// <param name="cancellationToken">Cancels the application's wait for the operation.</param>
    /// <returns>The provider's navigation result.</returns>
    public ValueTask<Result<WebViewException>> GoBackAsync(CancellationToken cancellationToken = default) =>
        RunAsync(new(WebViewCommandKind.Back), cancellationToken);

    /// <summary>Moves to the next entry in the embedded history.</summary>
    /// <param name="cancellationToken">Cancels the application's wait for the operation.</param>
    /// <returns>The provider's navigation result.</returns>
    public ValueTask<Result<WebViewException>> GoForwardAsync(CancellationToken cancellationToken = default) =>
        RunAsync(new(WebViewCommandKind.Forward), cancellationToken);

    /// <summary>Reloads the current document.</summary>
    /// <param name="cancellationToken">Cancels the application's wait for the operation.</param>
    /// <returns>The provider's navigation result.</returns>
    public ValueTask<Result<WebViewException>> ReloadAsync(CancellationToken cancellationToken = default) =>
        RunAsync(new(WebViewCommandKind.Reload), cancellationToken);

    /// <summary>Tries again to open an unavailable or failed engine on the current showing.</summary>
    public void Retry()
    {
        VerifyMutable();
        if (Status is not (WebViewStatus.Unavailable or WebViewStatus.Failed)) { return; }
        RetireEngine(WebViewStatus.Detached);
        _tracked?.RequestFrame();
    }

    private ValueTask<Result<WebViewException>> SetDocumentAsync(WebViewCommand command, CancellationToken token)
    {
        VerifyMutable();
        if (token.IsCancellationRequested) { return new(Cancelled()); }
        if (_session is null || Status != WebViewStatus.Ready) { return RunAsync(command, token); }
        _requested = command;
        ++_requestVersion;
        _submittedVersion = _requestVersion;
        return RunAsync(command, token);
    }

    private ValueTask<Result<WebViewException>> RunAsync(WebViewCommand command, CancellationToken token)
    {
        VerifyMutable();
        if (token.IsCancellationRequested) { return new(Cancelled()); }
        if (_session is { } session && Status == WebViewStatus.Ready) { return session.RunAsync(command, token); }
        return new(new Result<WebViewException>(Failure ?? new WebViewException(WebViewFailure.Detached, "The web view is not attached.")));
    }

    private static Result<WebViewException> Cancelled() =>
        new(new WebViewException(WebViewFailure.Cancelled, "The web view request was cancelled."));

    /// <inheritdoc/>
    protected override bool DefaultFocusable => Status == WebViewStatus.Ready && (!_hasPresented || _presented.Visible);

    /// <inheritdoc/>
    protected override SizeF MeasureCore(SizeF available) => new(Math.Min(available.Width, 400), Math.Min(available.Height, 240));

    /// <inheritdoc/>
    protected override void OnPaint(in PaintContext context)
    {
        if (_frame is { } frame && CanPresentFrame(frame))
        {
            context.Canvas.DrawImage(frame.Image, LocalBounds);
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            var failures = default(CleanupFailures);
            failures.Capture(_resources, static table => table.Dispose());
            failures.Capture(this, static view => view.TrackShowing(null));
            failures.Capture(this, static view => view.RetireEngine(WebViewStatus.Detached));
            failures.ThrowIfAny();
        }
        base.Dispose(disposing);
    }

    private void SetStatus(WebViewStatus status, WebViewException? failure = null)
    {
        Failure = failure;
        if (Status == status) { return; }
        Status = status;
        NotifyStatusChanged();
    }

    private void NotifyStatusChanged()
    {
        Surface?.RevalidateFocus();
        _statusChanged.Raise(Status);
    }

    private void DropFrame()
    {
        var frame = _frame;
        _frame = null;
        frame?.Dispose();
        if (frame is not null && !IsDisposed) { Invalidate(Affects.Paint); }
    }

    private void RetireEngine(WebViewStatus status, WebViewException? failure = null)
    {
        var site = _site;
        var session = _session;
        bool changedStatus = Status != status;
        bool changedNavigation = Navigation != default;
        _site = null;
        _session = null;
        _submittedVersion = 0;
        _pageCursor = null;
        Status = status;
        Failure = failure;
        Navigation = default;
        var failures = default(CleanupFailures);
        failures.Capture((this, session), static state => state.Item1.EndAttachment(state.session));
        failures.Capture(site, static retired => retired?.Dispose());
        failures.Capture(session, static retired => retired?.Dispose());
        if (!IsDisposingOrDisposed)
        {
            if (changedStatus && Status == status) { failures.Capture(this, static view => view.NotifyStatusChanged()); }
            if (changedNavigation && !IsDisposingOrDisposed && Navigation == default)
            {
                failures.Capture(this, static view => view._navigationChanged.Raise(default));
            }
        }
        failures.ThrowIfAny();
    }
}
