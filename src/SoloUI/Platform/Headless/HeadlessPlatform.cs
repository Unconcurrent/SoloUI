using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Headless;

/// <summary>
/// The in-memory platform for tests: no real windows, a virtual clock, injected input and recorded presentation.
/// </summary>
/// <remarks>
/// <para>
/// Injected events wait in a queue until <see cref="Wait"/> delivers them, exactly as a native backend translates events
/// only inside its wait. <see cref="Wait"/> never blocks: with nothing queued and a finite deadline it moves the virtual
/// clock to the deadline, so timers fire deterministically.
/// </para>
/// <para>
/// System services are asynchronous, as on Wayland, so this platform never runs a blocking native modal loop and never
/// calls <see cref="IPlatformEvents.RunPassInsideNativeModalLoop"/>.
/// </para>
/// </remarks>
internal sealed class HeadlessPlatform : IPlatform
{
    private static int RememberedOrigins => 16;

    private readonly Queue<HeadlessEvent> _queue = new(64);
    private readonly OriginRecord[] _origins = new OriginRecord[RememberedOrigins];
    private readonly HeadlessServices _services = new();
    private readonly List<HeadlessSurface> _surfaces = [];
    private IPlatformEvents? _events;
    private long _nextOrigin;
    private int _wakeRequested;
    private bool _disposed;

    /// <summary>Gets the virtual clock, which tests advance.</summary>
    public VirtualClock Clock { get; } = new();

    /// <inheritdoc/>
    public TimeProvider Time => Clock;

    /// <inheritdoc/>
    public SystemAppearance Appearance { get; private set; } = new(IsDark: false, Accent: Color.Empty);

    public bool PreferOverlayScrollBars { get; private set; }

    internal void SetOverlayScrollBars(bool preferred)
    {
        PreferOverlayScrollBars = preferred;
        _events?.ScrollBarStyleChanged();
    }

    /// <inheritdoc/>
    public IPlatformServices Services => _services;

    /// <summary>Gets the services with their test controls: clipboard contents, dialog answers and opened URLs.</summary>
    public HeadlessServices TestServices => _services;

    /// <summary>Gets or sets whether <see cref="Wait"/> delivers waiting service answers, as a real system answers by itself.</summary>
    /// <remarks>Turn it off to hold a dialog or clipboard read open, then answer it with CompletePending.</remarks>
    public bool AnswerServices { get; set; } = true;

    /// <summary>Gets or sets the refusal the next window creation returns, as a system out of resources would; then it clears.</summary>
    public PlatformException? RefuseNextWindow { get; set; }

    /// <summary>Gets or sets an exception the next window created throws from its modal mark, as a failing system would.</summary>
    public Func<bool, Exception?>? NextModalFailure { get; set; }

    internal Exception? NextWindowCreationFailure { get; set; }

    internal Exception? NextWindowShowFailure { get; set; }

    /// <summary>Gets or sets whether context menus open on the right release, as on Windows; false by default.</summary>
    public bool ContextMenuOnRelease { get; set; }

    /// <summary>Gets or sets the scale new surfaces start with.</summary>
    public float DefaultScale { get; set; } = 1f;
    internal bool RoutesLocalDesignerDrag { get; init; }
    internal Func<IWebViewSite, IWebViewSession>? CreateWebView { get; set; }

    /// <summary>Gets whether <see cref="Wake"/> was called since the last <see cref="Wait"/>.</summary>
    public bool IsWakeRequested => Volatile.Read(ref _wakeRequested) != 0;

    /// <summary>Gets the number of events waiting for <see cref="Wait"/>.</summary>
    public int PendingEventCount => _queue.Count;

    /// <inheritdoc/>
    public void Start(IPlatformEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_events is not null)
        {
            throw new InvalidOperationException("The platform has already started.");
        }

        _events = events;
    }

    /// <inheritdoc/>
    public void Wait(long deadline)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var woken = Interlocked.Exchange(ref _wakeRequested, 0) != 0;
        var answered = AnswerServices && _services.PendingCount > 0;
        if (answered)
        {
            _services.CompletePending();
        }

        if (_queue.Count == 0)
        {
            // A wake, like an answer, ends the wait at the current time; a real wait would return at once too.
            if (answered || woken)
            {
                return;
            }

            // Edge case: nothing to deliver. Jump to a finite deadline instead of sleeping; an infinite one returns at once.
            if (deadline != long.MaxValue)
            {
                Clock.AdvanceTo(deadline);
            }

            return;
        }

        // Events queued while delivering, such as a frame request answered at once, wait for the next call, like native
        // events arriving during translation.
        for (var remaining = _queue.Count; remaining > 0; remaining--)
        {
            _queue.Dequeue().Deliver(this, _events);
        }
    }

    /// <inheritdoc/>
    public void Wake() => Interlocked.Exchange(ref _wakeRequested, 1);

    /// <inheritdoc/>
    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);

        // The contract never lets the core ask for an empty size; catching it here exposes a core that does.
        if (options.Size.Width <= 0 || options.Size.Height <= 0)
        {
            throw new ArgumentException("The core always requests a window size; it was empty.", nameof(options));
        }

        if (RefuseNextWindow is { } refusal)
        {
            RefuseNextWindow = null;
            return new Result<IPlatformWindow, PlatformException>(refusal);
        }

        if (NextWindowCreationFailure is { } failure)
        {
            NextWindowCreationFailure = null;
            throw failure;
        }

        var window = new HeadlessWindow(this, options, events) { ModalFailure = NextModalFailure, ShowFailure = NextWindowShowFailure };
        NextWindowShowFailure = null;
        NextModalFailure = null;
        _surfaces.Add(window);
        return new Result<IPlatformWindow, PlatformException>(window);
    }

    /// <inheritdoc/>
    public Result<IPlatformPopup, PlatformException> CreatePopup(
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (owner is not HeadlessSurface headlessOwner || headlessOwner.Platform != this || headlessOwner.IsDisposed)
        {
            var error = new PlatformException("The popup owner is not a live surface of this platform.");
            return new Result<IPlatformPopup, PlatformException>(error);
        }

        if (placement.GrabsInput && !IsCurrentOrigin(origin, headlessOwner, OriginUse.PopupGrab))
        {
            return new(new PlatformException("The popup needs live input from its owner."));
        }

        var popup = new HeadlessPopup(this, headlessOwner, placement, events)
        {
            OpeningPress = placement.TracksOpeningPress ? origin : InputOrigin.None,
        };
        _surfaces.Add(popup);
        popup.Show();
        return new Result<IPlatformPopup, PlatformException>(popup);
    }

    /// <summary>Injects a system light/dark or accent change, delivered at the next <see cref="Wait"/>.</summary>
    /// <param name="appearance">The new appearance.</param>
    public void ChangeAppearance(SystemAppearance appearance) =>
        Enqueue(new HeadlessEvent(HeadlessEventKind.AppearanceChanged, null) { Appearance = appearance });

    /// <summary>Injects a display connection failure, delivered at the next <see cref="Wait"/>.</summary>
    /// <param name="error">The failure.</param>
    public void LoseConnection(PlatformException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Enqueue(new HeadlessEvent(HeadlessEventKind.ConnectionLost, null) { Error = error });
    }

    /// <summary>Records the appearance being delivered, so <see cref="Appearance"/> changes together with its event.</summary>
    internal void ApplyAppearance(SystemAppearance appearance) => Appearance = appearance;

    /// <summary>Gets whether the platform was disposed.</summary>
    public bool IsDisposed => _disposed;

    /// <inheritdoc/>
    /// <remarks>Waiting service answers are cancelled, so their awaiters complete instead of waiting forever.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        // Terminal state: every surface ends, ending its drags and dialogs, and every other waiting answer is cancelled;
        // services asked afterwards answer at once with the same cancellation.
        _disposed = true;
        foreach (var surface in _surfaces.ToArray())
        {
            surface.Dispose();
        }

        _services.CancelAll();
    }

    /// <summary>Gets the number of live surfaces the platform tracks.</summary>
    internal int LiveSurfaceCount => _surfaces.Count;

    internal HeadlessSurface? FindLocalTextDrag(DragData data)
    {
        foreach (HeadlessSurface surface in _surfaces)
        {
            if (ReferenceEquals(surface.OutgoingDragData, data)) { return surface; }
        }
        return null;
    }

    /// <summary>Stops tracking a disposed surface, so the platform keeps only live ones.</summary>
    internal void Forget(HeadlessSurface surface) => _surfaces.Remove(surface);

    /// <summary>Gets the live popups owned by <paramref name="owner"/>.</summary>
    internal HeadlessPopup[] PopupsOwnedBy(HeadlessSurface owner) =>
        [.. _surfaces.OfType<HeadlessPopup>().Where(popup => popup.Owner == owner && !popup.IsDisposed)];

    /// <summary>Queues an event for the next <see cref="Wait"/>.</summary>
    internal void Enqueue(in HeadlessEvent headlessEvent) => _queue.Enqueue(headlessEvent);

    /// <summary>Issues a new input origin for an event on <paramref name="surface"/>.</summary>
    /// <param name="surface">The surface the event arrived on.</param>
    /// <param name="kind">What the event was, which decides the operations its origin may authorize.</param>
    /// <param name="button">The pressed pointer button, for a pointer press.</param>
    /// <param name="key">The pressed key, for a key press.</param>
    internal InputOrigin IssueOrigin(
        HeadlessSurface surface, OriginKind kind, PointerButton button = PointerButton.None, Key key = Key.None)
    {
        var token = ++_nextOrigin;
        _origins[token % RememberedOrigins] = new OriginRecord(surface, kind, button, key, Released: false);
        return new InputOrigin(token);
    }

    /// <summary>Records a release, so the presses it ends no longer authorize grabs that need a held press.</summary>
    internal void Release(HeadlessSurface surface, PointerButton button, Key key)
    {
        for (var index = 0; index < _origins.Length; index++)
        {
            var record = _origins[index];
            if (record.Surface == surface
                && ((record.Kind == OriginKind.PointerPress && record.Button == button && button != PointerButton.None)
                    || (record.Kind == OriginKind.KeyPress && record.Key == key && key != Key.None)))
            {
                _origins[index] = record with { Released = true };
            }
        }
    }

    /// <summary>
    /// Gets whether <paramref name="origin"/> may authorize <paramref name="use"/> on <paramref name="surface"/>: one of the most
    /// recent origins, from that surface, of the right kind and, where the system needs it, still held. These are the checks a
    /// real backend makes before it uses the serial behind an origin.
    /// </summary>
    internal bool IsCurrentOrigin(InputOrigin origin, HeadlessSurface surface, OriginUse use)
    {
        if (origin.Token <= 0 || origin.Token > _nextOrigin || _nextOrigin - origin.Token >= RememberedOrigins)
        {
            return false;
        }

        var record = _origins[origin.Token % RememberedOrigins];
        if (record.Surface != surface)
        {
            return false;
        }

        return use switch
        {
            // Interactive moves, resizes and drags continue an implicit pointer grab, so the press must still be held.
            // A finger held on a drag source continues as the same kind of grab.
            OriginUse.HeldPointerPress => record.Kind is OriginKind.PointerPress or OriginKind.TouchPress && !record.Released,

            // A popup grab follows the real trigger on either provider convention.
            OriginUse.PopupGrab => record.Kind is OriginKind.PointerPress or OriginKind.TouchPress or OriginKind.KeyPress ||
                ContextMenuOnRelease && record.Kind == OriginKind.ContextMenuRelease && record.Button == PointerButton.Right,

            // A window menu follows a press, held or released, or a key press; hover never carries it.
            OriginUse.WindowMenu => record.Kind is OriginKind.PointerPress or OriginKind.KeyPress,
            _ => throw new ArgumentOutOfRangeException(nameof(use), use, "Unknown origin use."),
        };
    }


    private readonly record struct OriginRecord(HeadlessSurface? Surface, OriginKind Kind, PointerButton Button, Key Key, bool Released);
}

/// <summary>What kind of input an origin came from.</summary>
internal enum OriginKind
{
    Other,
    PointerPress,
    TouchPress,
    KeyPress,
    ContextMenuRelease,
}

/// <summary>What an origin is asked to authorize.</summary>
internal enum OriginUse
{
    HeldPointerPress,
    PopupGrab,
    WindowMenu,
}
