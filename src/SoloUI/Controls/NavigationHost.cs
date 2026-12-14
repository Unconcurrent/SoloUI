using System.Diagnostics.CodeAnalysis;
using System.Drawing;

namespace SoloUI.Controls;

/// <summary>Creates typed navigation hosts from local page factories.</summary>
public static class NavigationHost
{
    /// <summary>Creates a host from a synchronous local page factory.</summary>
    /// <typeparam name="TRoute">The value identifying an application page.</typeparam>
    /// <param name="createPage">Creates a fresh detached page for the route on the UI thread.</param>
    /// <remarks>A factory exception becomes the error in the navigation result and leaves the current history intact.</remarks>
    [SuppressMessage("Design", "CA1031", Justification = "Application factories can report any exception as a navigation failure.")]
    public static NavigationHost<TRoute> FromFactory<TRoute>(Func<TRoute, Control> createPage) where TRoute : notnull
    {
        ArgumentNullException.ThrowIfNull(createPage);
        return new((route, _) =>
        {
            try { return new(new Result<Control, Exception>(createPage(route))); }
            catch (Exception error) { return new(new Result<Control, Exception>(error)); }
        });
    }
}

/// <summary>Displays one application page and owns its typed Back and Forward history.</summary>
/// <typeparam name="TRoute">The value identifying an application page.</typeparam>
public sealed class NavigationHost<TRoute> : IDisposable where TRoute : notnull
{
    private readonly Func<TRoute, CancellationToken, ValueTask<Result<Control, Exception>>> _preparePage;
    private readonly List<Entry> _history = [];
    private readonly UIEvent<EventArgs> _historyChanged;
    private readonly HostView _view;
    private PageSlot _active;
    private PageSlot _staging;
    private int _cursor = -1;
    private Request? _pending;
    private Queue<Request>? _queued;
    private bool _switching;
    private bool _draining;

    /// <summary>Creates a host that asks the application to prepare a page for each admitted navigation.</summary>
    /// <param name="preparePage">
    /// Runs on the UI thread and returns a new, detached page control or a preparation failure.
    /// Existing children and top-level windows or popups remain with their original owners.
    /// The cancellation token signals when the request is retired. The presenter must leave the live page in place.
    /// </param>
    public NavigationHost(Func<TRoute, CancellationToken, ValueTask<Result<Control, Exception>>> preparePage)
    {
        ArgumentNullException.ThrowIfNull(preparePage);
        _preparePage = preparePage;
        _active = new PageSlot(this);
        _staging = new PageSlot(this) { Visible = false };
        _view = new HostView(this, _active, _staging);
        _historyChanged = new(_view);
    }

    /// <summary>Gets the control to place in a window or pane. Its lifetime owns the presented pages.</summary>
    public Control View => _view;

    /// <summary>Gets the committed page, or null while the host is empty.</summary>
    public Control? CurrentPage => !_view.IsDisposingOrDisposed && _cursor >= 0 ? _active.Page : null;

    /// <summary>Gets whether an earlier history entry is available.</summary>
    public bool CanGoBack => CurrentPage is not null && _cursor > 0;

    /// <summary>Gets whether a later history entry is available.</summary>
    public bool CanGoForward => CurrentPage is not null && _cursor + 1 < _history.Count;

    /// <summary>Occurs after the current page and history change together. The sender is <see cref="View"/>.</summary>
    public event UIHandler<EventArgs>? HistoryChanged
    {
        add => _historyChanged.Add(value);
        remove => _historyChanged.Remove(value);
    }

    /// <summary>Reads the committed route if there is a current page.</summary>
    /// <param name="route">The current route on success.</param>
    /// <returns>Whether the host has a current route.</returns>
    public bool TryGetCurrentRoute([MaybeNullWhen(false)] out TRoute route)
    {
        if (CurrentPage is not null)
        {
            route = _history[_cursor].Route;
            return true;
        }
        route = default;
        return false;
    }

    /// <summary>Prepares a fresh page in the view's current showing. A successful visit replaces any Forward entries.</summary>
    /// <param name="route">The destination route.</param>
    /// <returns>True if committed, false if unavailable or superseded, or a preparation error.</returns>
    public ValueTask<Result<bool, Exception>> NavigateAsync(TRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return Submit(Navigation.Visit, route);
    }

    /// <summary>Prepares the preceding entry in this host's history.</summary>
    /// <returns>True if committed, false if unavailable or superseded, or a preparation error.</returns>
    public ValueTask<Result<bool, Exception>> GoBackAsync() => Submit(Navigation.Back, default);

    /// <summary>Prepares the following entry in this host's history.</summary>
    /// <returns>True if committed, false if unavailable or superseded, or a preparation error.</returns>
    public ValueTask<Result<bool, Exception>> GoForwardAsync() => Submit(Navigation.Forward, default);

    /// <summary>Disposes the host's view and the pages it owns.</summary>
    public void Dispose() => _view.Dispose();

    private CleanupFailures Release()
    {
        var failures = default(CleanupFailures);
        failures.Capture(this, static host => host.RetirePending());
        FinishQueuedRequests();
        _history.Clear();
        _cursor = -1;
        return failures;
    }

    private ValueTask<Result<bool, Exception>> Submit(Navigation direction, TRoute? route, CancellationToken routedLifetime = default)
    {
        _view.VerifyPartOwnerAccess();
        if (_view.Surface?.Host is not { Native: not null, IsRetiring: false } showing) { return new(NoMove); }
        if (!_switching && AtBound(direction)) { return new(NoMove); }
        var request = new Request(direction, route, showing, _view.Attachment, routedLifetime);
        if (_switching)
        {
            (_queued ??= new()).Enqueue(request);
        }
        else
        {
            Start(request);
        }
        return new(request.Completion.Task);
    }

    private void Start(Request request)
    {
        if (!OwnsShowing(request) || AtBound(request.Direction))
        {
            request.Completion.SetResult(NoMove);
            return;
        }

        int destination = request.Direction == Navigation.Back ? _cursor - 1 : _cursor + 1;
        TRoute route = request.Route is { } visit && request.Direction == Navigation.Visit
            ? visit : _history[destination].Route;
        var former = _pending;
        _pending = request;
        request.Showing.Application.Boundary.Observe(new ValueTask(PrepareAsync(request, former, route, destination)));
    }

    private bool AtBound(Navigation direction) =>
        direction == Navigation.Back && !CanGoBack || direction == Navigation.Forward && !CanGoForward;

    private async Task PrepareAsync(Request request, Request? former, TRoute route, int destination)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(request.Showing.ShowingLifetime);
        request.Cancellation = cancellation;
        using var registration = cancellation.Token.Register(request.CompleteRetired);
        using var inputRegistration = request.RoutedLifetime.Register(() => RetireRequest(request));
        Control? ownedPage = null;
        try
        {
            if (former is not null) { RetireRequest(former); }
            if (!IsCurrent(request)) { return; }
            var prepared = await _preparePage(route, cancellation.Token);
            _view.VerifyOwnerThread();
            if (prepared.IsSuccess)
            {
                var page = prepared.Value;
                if (CanTakePage(page))
                {
                    ownedPage = page;
                    if (IsCurrent(request)) { StageAndCommit(request, route, destination, page); }
                }
                else if (IsCurrent(request))
                {
                    request.Completion.TrySetResult(new(new InvalidOperationException(
                        "The presenter must return a fresh, detached page control created on the UI thread.")));
                }
            }
            else if (IsCurrent(request))
            {
                request.Completion.TrySetResult(new(prepared.Error));
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            if (request.Committed)
            {
                request.Completion.TrySetResult(new(true));
                var application = request.Showing.Application;
                application.Boundary.Observe(application.ReportBuiltInFailureAsync(_view, failure));
            }
            else if (!request.Completion.TrySetException(failure)) { throw; }
        }
        finally
        {
            if (ReferenceEquals(_pending, request)) { _pending = null; }
            request.CompleteRetired();
            try
            {
                if (ownedPage is not null && ownedPage.Parent is null && !ownedPage.IsDisposingOrDisposed) { ownedPage.Dispose(); }
            }
            finally
            {
                if (!_switching) { DrainQueuedRequests(); }
            }
        }
    }

    private bool CanTakePage([NotNullWhen(true)] Control? page) =>
        page is not (null or Window or Popup) && page != _view && page.CanDeliverOwnedEvent &&
        page.Parent is null && page.Surface is null;

    private void StageAndCommit(Request request, TRoute route, int destination, Control page)
    {
        _switching = true;
        try
        {
            var staging = _staging;
            if (staging.AdoptionRefusal(page) is { } refusal)
            {
                request.Completion.TrySetResult(new(refusal));
                return;
            }

            var failures = staging.InsertPublicChildCapturing(0, page);
            if (!IsCurrent(request) || staging.Page != page || failures.HasFailures || page.IsDisposingOrDisposed)
            {
                if (staging.Page == page && !page.IsDisposingOrDisposed)
                {
                    failures.Capture(page, static candidate => candidate.Dispose());
                }
                failures.ThrowIfAny();
                return;
            }
            failures = Control.InTreeOperation((Host: this, Request: request, Route: route, Destination: destination, Page: page),
                static state => state.Host.Commit(state.Request, state.Route, state.Destination, state.Page));
            if (IsAttachedToShowing(request) && CurrentPage == page) { _historyChanged.Raise(EventArgs.Empty); }
            failures.ThrowIfAny();
            request.Completion.TrySetResult(new(true));
        }
        finally
        {
            _switching = false;
        }
    }

    private CleanupFailures Commit(Request request, TRoute route, int destination, Control page)
    {
        var outgoing = _active;
        var oldPage = CurrentPage;
        var surface = _view.Surface;
        var formerFocus = surface?.FocusedControl;
        int focusRequest = surface?.FocusRequestEpoch ?? 0;
        bool restoreFocus = oldPage is not null && Contains(oldPage, formerFocus);
        if (restoreFocus && _cursor >= 0)
        {
            _history[_cursor] = new(_history[_cursor].Route, formerFocus?.Name);
        }

        _staging.Visible = true;
        (_active, _staging) = (_staging, outgoing);
        if (request.Direction == Navigation.Visit)
        {
            _history.RemoveRange(destination, _history.Count - destination);
            _history.Add(new(route, null));
        }
        _cursor = destination;
        _pending = null;
        request.MarkCommitted();

        var failures = default(CleanupFailures);
        failures.Capture(outgoing, static slot => slot.Visible = false);
        if (oldPage is not null && outgoing.Page == oldPage)
        {
            // Detach first so OnDetached can release its own resources before any remaining owner cleanup.
            failures.Add(outgoing.RemoveChildCapturing(oldPage));
            if (oldPage.Parent is null && !oldPage.IsDisposingOrDisposed)
            {
                failures.Capture(oldPage, static previous => previous.Dispose());
            }
        }

        if (!OwnsShowing(request) || CurrentPage != page) { return failures; }
        if (restoreFocus && surface is { HoldsKeyboard: true } && surface.FocusRequestEpoch == focusRequest)
        {
            var named = _history[_cursor].FocusName is { Length: > 0 } name
                ? page.Name == name ? page : page.Find<Control>(name) : null;
            var target = named is { CanHoldFocus: true } ? named : TreeOrder.FindFocusable(page, page, forward: true);
            failures.Capture(target, static control => control?.Focus());
        }
        return failures;
    }

    private bool IsAttachedToShowing(Request request) => !_view.IsDisposingOrDisposed && _view.Attachment == request.Attachment &&
        _view.Surface?.Host == request.Showing && request.Showing is { Native: not null, IsRetiring: false };

    private bool OwnsShowing(Request request) => IsAttachedToShowing(request) && !request.RoutedLifetime.IsCancellationRequested;

    private bool IsCurrent(Request request) =>
        ReferenceEquals(_pending, request) && !request.Completion.Task.IsCompleted && OwnsShowing(request);

    private void RetirePending()
    {
        var request = _pending;
        _pending = null;
        if (request is not null) { RetireRequest(request); }
    }

    private void RetireDetachedRequest()
    {
        if (_pending is { } request && !OwnsShowing(request)) { RetirePending(); }
    }

    private void RetireRequest(Request request)
    {
        if (request.Committed) { return; }
        try
        {
            request.Retire();
        }
        catch (AggregateException failure) when (request.RoutedLifetime.CanBeCanceled)
        {
            var application = request.Showing.Application;
            application.Boundary.Observe(application.ReportRetiredActionFailureAsync(_view, failure.Flatten()));
        }
    }

    private void DrainQueuedRequests()
    {
        if (_draining) { return; }
        _draining = true;
        try
        {
            while (_queued?.TryDequeue(out var request) == true) { Start(request); }
        }
        finally { _draining = false; }
    }

    private void FinishQueuedRequests()
    {
        while (_queued?.TryDequeue(out var request) == true) { request.CompleteRetired(); }
    }

    private void PageRemoved(PageSlot slot)
    {
        if (slot == _active && slot.Page is null && _cursor >= 0 && !_view.IsDisposingOrDisposed)
        {
            _history.Clear();
            _cursor = -1;
            RetirePending();
            _historyChanged.Raise(EventArgs.Empty);
        }
    }

    private static bool Contains(Control page, Control? child)
    {
        for (var current = child; current is not null; current = current.Parent)
        {
            if (current == page) { return true; }
        }
        return false;
    }

    private static Result<bool, Exception> NoMove => new(false);
    private enum Navigation { Visit, Back, Forward }
    private readonly record struct Entry(TRoute Route, string? FocusName);

    private sealed class Request(Navigation direction, TRoute? route, WindowHost showing, int attachment, CancellationToken routedLifetime)
    {
        internal Navigation Direction { get; } = direction;
        internal TRoute? Route { get; } = route;
        internal WindowHost Showing { get; } = showing;
        internal int Attachment { get; } = attachment;
        internal CancellationToken RoutedLifetime { get; } = routedLifetime;
        internal TaskCompletionSource<Result<bool, Exception>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenSource? Cancellation { get; set; }
        internal bool Committed { get; private set; }

        internal void Retire()
        {
            CompleteRetired();
            Cancellation?.Cancel();
        }

        internal void MarkCommitted() => Committed = true;

        internal void CompleteRetired()
        {
            if (!Committed) { Completion.TrySetResult(NoMove); }
        }
    }

    private sealed class PageSlot(NavigationHost<TRoute> owner) : Control
    {
        internal Control? Page => PublicChildCount == 0 ? null : PublicChild(0);

        internal override bool HasWidthDependentHeight => Page is { Visible: true, HasWidthDependentAutoHeight: true };

        internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
            Page is { Visible: true } page
                ? ProjectedDesiredSize(new SizeF(width, page.HeightForAlignedWidth(0, width, page.DesiredSize))).Height
                : measuredHeight;

        protected override SizeF MeasureCore(SizeF available) => Page?.Measure(available) ?? SizeF.Empty;
        protected override void ArrangeCore(SizeF size) => DockAnchorLayout.Arrange(this, new RectangleF(PointF.Empty, size));
        protected override void OnControlRemoved(Control control) => owner.PageRemoved(this);
    }

    private sealed class HostView : Control, IHistoryNavigationView
    {
        private readonly NavigationHost<TRoute> _owner;

        internal HostView(NavigationHost<TRoute> owner, PageSlot active, PageSlot staging)
        {
            _owner = owner;
            AddPart(active, above: false);
            AddPart(staging, above: false);
        }

        internal override bool HasWidthDependentHeight => _owner._active.HasWidthDependentAutoHeight;

        internal override float HeightForArrangedWidth(float width, float measuredHeight)
        {
            var active = _owner._active;
            float height = active.HeightForAlignedWidth(0, width, active.DesiredSize);
            return ProjectedDesiredSize(new SizeF(width, height)).Height;
        }

        protected override SizeF MeasureCore(SizeF available) => _owner._active.Measure(available);
        protected override void ArrangeCore(SizeF size) => _owner._active.ArrangeExact(new RectangleF(PointF.Empty, size));
        protected override void OnDetached(Window window) => _owner.RetireDetachedRequest();
        private protected override CleanupFailures ReleaseFrameworkState() => _owner.Release();

        ValueTask<Result<bool, Exception>> IHistoryNavigationView.NavigateHistoryAsync(bool forward, CancellationToken lifetime) =>
            _owner.Submit(forward ? Navigation.Forward : Navigation.Back, default, lifetime);
    }
}
