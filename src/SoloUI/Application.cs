using SoloUI.Platform;

namespace SoloUI;

/// <summary>The application: its event loop, windows, dispatcher and unhandled-exception handling.</summary>
/// <remarks>
/// Create one, configure it, then call <see cref="Run(Window)"/> on its owning thread:
/// <code>
/// using var app = new Application();
/// app.UnhandledException += (s, e) => { Log(e.Exception); return default; };
/// var result = app.Run(mainWindow);
/// </code>
/// </remarks>
public sealed partial class Application : IDisposable
{
    private static readonly Lock _creation = new();
    private static Application? _running;
    private static bool _claimed;

    [ThreadStatic]
    private static Application? _testScope;

    // The application most recently made on this thread, for setter events raised before it runs; tests make several.
    [ThreadStatic]
    private static Application? _madeOnThread;

    private readonly List<Task> _pendingBeforeRun = [];
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly bool _ownsProcessClaim;
    private bool _ended;

    private readonly List<WindowHost> _hosts = [];
    private IPlatform? _platform;
    private readonly PlatformException? _unavailable;
    private bool _ownsPlatform;
    private readonly bool _selectNative;
    private bool _disposed;
    private bool _servicesReady;
    private Theme? _systemTheme;
    private SystemAppearance _themeAppearance;
    private HandlerList<ApplicationExceptionEventArgs> _unhandledException;
    private Window? _mainWindow;
    private PlatformException? _connectionError;
    private ResourceUnavailableException? _resourceError;
    private bool _started;
    private SynchronizationContext? _previousContext;
    private bool _inPass;

    /// <summary>Creates the process application for managed setup on the calling thread.</summary>
    /// <exception cref="InvalidOperationException">The process application has not been disposed.</exception>
    /// <remarks><see cref="Run(Window)"/> acquires the native platform and reports an expected acquisition failure.</remarks>
    public Application()
        : this(platform: null, unavailable: null, ownsPlatform: false, claimProcess: true)
    {
        _selectNative = true;
    }

    /// <summary>Creates the process's one application over <paramref name="platform"/>.</summary>
    /// <param name="platform">The platform, such as a headless one in tests.</param>
    /// <param name="ownsPlatform">Whether the application disposes the platform when its run ends.</param>
    /// <returns>The application.</returns>
    /// <exception cref="InvalidOperationException">The process application has not been disposed.</exception>
    internal static Application CreateProcessApplication(IPlatform platform, bool ownsPlatform = false)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return new Application(platform, unavailable: null, ownsPlatform, claimProcess: true);
    }

    /// <summary>Creates an application over <paramref name="platform"/>, for tests; not limited to one per process.</summary>
    internal Application(IPlatform? platform)
        : this(platform, unavailable: null, ownsPlatform: false)
    {
    }

    /// <summary>Creates an application over <paramref name="platform"/>, or none and the reason, owning it when asked.</summary>
    /// <param name="platform">The platform, or null when none could be made.</param>
    /// <param name="unavailable">Why no platform could be made, which <see cref="Run(Window)"/> returns.</param>
    /// <param name="ownsPlatform">Whether the application disposes the platform when its run ends.</param>
    /// <param name="claimProcess">Whether the application reserves the process slot through disposal.</param>
    internal Application(IPlatform? platform, PlatformException? unavailable, bool ownsPlatform, bool claimProcess = false)
    {
        _platform = platform;
        _unavailable = unavailable;
        _ownsPlatform = ownsPlatform && platform is not null;
        Posts = new PostQueue(Wake);
        Boundary = new EventBoundary(ReportAsync);
        Dispatcher = new Dispatcher(Posts);
        Clipboard = new Clipboard(this);
        Notifications = new DesktopNotifications(this);
        StatusItems = new DesktopStatusItems(this);
        Fonts = new Text.FontCatalogue(this);

        if (claimProcess) { ClaimProcess(); }
        _ownsProcessClaim = claimProcess;

        // Only an application that was made completely owns setter events raised on this thread before it runs.
        _madeOnThread = this;
    }

    /// <summary>Occurs when application code throws: a handler, posted work or a timer tick, synchronously or after an await.</summary>
    /// <remarks>Set <see cref="ApplicationExceptionEventArgs.Handled"/> to keep running.
    /// Otherwise <see cref="Run(Window)"/> rethrows.</remarks>
    public event UIHandler<ApplicationExceptionEventArgs>? UnhandledException
    {
        add
        {
            VerifyConfigurationAccess();
            _unhandledException.Add(value);
        }

        remove
        {
            ThrowIfNotOwningThread();
            _unhandledException.Remove(value);
        }
    }

    /// <summary>Gets the running application on the UI thread, or <see langword="null"/> outside <see cref="Run(Window)"/>.</summary>
    public static Application? Current =>
        _testScope ?? (_running is { } app && app.Dispatcher.CheckAccess() ? app : null);

    /// <summary>Gets whether this application has entered its running context and has yet to end it.</summary>
    public bool IsRunning => ReferenceEquals(Current, this);

    /// <summary>Gets the dispatcher that runs work on the UI thread.</summary>
    public Dispatcher Dispatcher { get; }

    /// <summary>Gets or sets the theme request inherited by windows without a local request.</summary>
    public Theme DefaultTheme
    {
        get
        {
            ThrowIfNotOwningThread();
            return field;
        }
        set
        {
            ThrowIfNotOwningThread();
            ObjectDisposedException.ThrowIf(_ended, this);
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            foreach (var host in _hosts)
            {
                if (host.Root.Root is Window window)
                {
                    window.InvalidateApplicationTheme();
                }
            }
        }
    } = Theme.Default;

    internal Theme ResolveTheme(Theme request)
    {
        if (!ReferenceEquals(request, Theme.Default))
        {
            return request;
        }

        var appearance = _platform?.Appearance ?? default;
        if (_systemTheme is null || _themeAppearance != appearance)
        {
            _systemTheme = _platform?.ResolveDefaultTheme(appearance) ?? Theme.ForAppearance(appearance);
            _themeAppearance = appearance;
        }

        return _systemTheme;
    }

    internal bool IsSystemLightTheme(Theme theme) => ReferenceEquals(theme, _systemTheme) && !_themeAppearance.IsDark;

    internal PostQueue Posts { get; }

    internal EventBoundary Boundary { get; }

    internal TimerQueue Timers { get; } = new();

    internal IPlatform Platform => _platform ?? throw new InvalidOperationException("The application is not running.");

    /// <summary>Gets the platform, or null for an application made without one.</summary>
    internal IPlatform? PlatformIfAny => _platform;

    internal bool QuitOnMacCommandQ { get; init; }

    private readonly List<(string Family, OneFont.FontFace Face, byte[] Data)> _applicationFonts = [];
    private Text.FontRegistry? _fonts;
    private Text.TextLayoutCache? _textLayouts;

    /// <summary>
    /// Gets the application's one font registry, shared by every window: bundled fonts, the system's exact families and
    /// fallback faces, with their caches kept for the application's lifetime.
    /// </summary>
    /// <exception cref="InvalidOperationException">The application has no platform yet, so no system fonts can be asked for.</exception>
    internal Text.FontRegistry FontResources => _fonts ??= CreateFonts();

    /// <summary>
    /// Gets the application's one cache of shaped and laid out text, shared by every window, in logical units independent
    /// of any surface's scale (section 17).
    /// </summary>
    /// <exception cref="InvalidOperationException">The application has no platform yet, so no system fonts can be asked for.</exception>
    internal Text.TextLayoutCache TextLayouts => _textLayouts ??= new Text.TextLayoutCache(FontResources);

    private void ReleaseFontCaches()
    {
        _textLayouts = null;
        _fonts = null;
        _applicationFonts.Clear();
    }

    internal TimeProvider Time => Platform.Time;

    internal long Timestamp => Platform.Time.GetTimestamp();

    internal IReadOnlyList<WindowHost> Hosts => _hosts;

    // A host which owns recoverable sessions may keep the other windows running after a failed native turn.
    internal Action<Exception, string>? RecoverTurn { get; set; }

    /// <summary>Runs one loop pass: wait, window events, posts, due timers.</summary>
    /// <param name="deadline">The platform timestamp the wait may last until.</param>
    /// <param name="timerCutoff">Optional fixed time for timers in a browser turn.</param>
    internal void RunPass(long deadline, long? timerCutoff = null)
    {
        if (!_inPass && _resourceError is null)
        {
            try { Platform.Wait(deadline); }
            catch (Exception failure) when (RecoverTurn is { } recover) { recover(failure, "platform wait"); }
            try { RunManagedPass(timerCutoff); }
            catch (Exception failure) when (RecoverTurn is { } recover) { recover(failure, "event loop"); }
        }
    }

    private void RunManagedPass(long? timerCutoff = null)
    {
        if (_inPass || _resourceError is not null || HostedDispatchStopped)
        {
            return;
        }

        _inPass = true;
        try
        {
            RunManagedPassCore(timerCutoff);
        }
        catch (ResourceUnavailableException error) when (error.IsFrameworkFailure)
        {
            // A failed frame has not published its working image. Keep the typed failure through retirement.
            _resourceError ??= error;
        }
        finally
        {
            _inPass = false;
        }
    }

    private void RunManagedPassCore(long? timerCutoff)
    {
        RestorePersonalization();
        // Index loops from the end: a window closing during its own events leaves the rest in place, and nothing allocates.
        for (var index = _hosts.Count - 1; index >= 0 && !HostedDispatchStopped; index--)
        {
            if (index < _hosts.Count)
            {
                var host = _hosts[index];
                ApplyPendingConfiguration(host);
                if (HostedDispatchStopped) { return; }
                host.ProcessDragRefusals();
                ProcessWindowEvents(host);
            }
        }

        if (HostedDispatchStopped) { return; }
        var batch = Posts.TakeBatch();
        for (var index = 0; index < batch.Count && !HostedDispatchStopped; index++)
        {
            Boundary.Run(batch[index]);
        }

        if (_resourceError is not null || HostedDispatchStopped)
        {
            return;
        }

        if (_audio is { HasPlaybackProgress: true } audio)
        {
            audio.PublishPlaybackProgress();
        }
        if (HostedDispatchStopped) { return; }
        Timers.FireDue(timerCutoff ?? Timestamp, Boundary, _hosted ? this : null);
        if (HostedDispatchStopped) { return; }
        RestorePersonalization();
        for (var index = _hosts.Count - 1; index >= 0 && _resourceError is null && !HostedDispatchStopped; index--)
        {
            if (index < _hosts.Count)
            {
                try { RunFrame(_hosts[index]); }
                catch (Exception failure) when (RecoverTurn is { } recover) { recover(failure, "frame"); }
            }
        }
    }

    // Section 5 step 5: a frame for a window with pending work whose display can take a new image. A window whose display
    // is busy asks once for readiness; a freed buffer only presents again what is already painted.
    private static void RunFrame(WindowHost host)
    {
        if (host.Offscreen is { } offscreen)
        {
            offscreen.Configure();
            if (host.Root.NeedsFrame) host.Frame.Run();
            return;
        }
        // Windows and popups alike: presentation needs only the shared native surface.
        if (host.Native is not { } surface)
        {
            return;
        }

        if (host.Graphics is { } graphics)
        {
            if (host.GraphicsDeadline > host.Application.Timestamp) { return; }
            // The scene can move beneath a resting pointer with no pending changes to the controls.
            graphics.PrepareLayout();
            if (host.IsRetiring || host.Graphics != graphics) return;
            if (host.Root.NeedsFrame) { host.Frame.Run(); }
            else { host.Frame.Present(surface); }
            return;
        }

        if (host.IsPresentationAvailable)
        {
            host.IsPresentationAvailable = false;
            host.Frame.Present(surface);
        }

        if (!host.Root.NeedsFrame || !host.IsConfigured)
        {
            return;
        }

        if (host.IsDisplayReady)
        {
            host.Frame.Run();
        }
        else if (!host.IsFrameRequested)
        {
            host.IsFrameRequested = true;
            surface.RequestFrame();
        }
    }

    /// <summary>Runs passes without waiting until nothing is left to do now, for tests.</summary>
    /// <param name="platformHasEvents">Whether the platform still holds events to deliver.</param>
    /// <exception cref="InvalidOperationException">Work keeps arriving after many passes, such as a post that re-posts itself.</exception>
    internal void RunUntilIdle(Func<bool> platformHasEvents)
    {
        if (_hosted) { RunHostedUntilIdle(platformHasEvents); }
        else { DrainUntilIdle(platformHasEvents); }
    }

    private void DrainUntilIdle(Func<bool> platformHasEvents, long? timerCutoff = null)
    {
        ThrowHostedFailure();
        for (var pass = 0; pass < 10_000; pass++)
        {
            RunPass(Timestamp, timerCutoff);
            ThrowHostedFailure();
            if (HostedDispatchStopped || !platformHasEvents() && !HasPendingDispatch && Timers.NextDeadline > (timerCutoff ?? Timestamp) &&
                !HasProcessableEvents())
            {
                return;
            }
        }

        throw new InvalidOperationException("The application did not become idle.");
    }

    private static void ApplyPendingConfiguration(WindowHost host)
    {
        if (host.TakePendingConfiguration(out var configuration))
        {
            host.ApplyConfiguration(configuration);
        }
        host.ApplyPendingBackdrop();
    }

    // Strict order per surface: an event, its handlers, bubbling and default actions complete before the next is taken. A
    // suspended route parks input. Native activation still applies to a modal-blocked surface.
    private void ProcessWindowEvents(WindowHost host)
    {
        // A handler may close the window; its retired host takes no more input.
        while (host.Root.Host == host && !HostedDispatchStopped)
        {
            WindowInput input;
            if (host.IsRouteSuspended)
            {
                if (!host.CanDispatchModalActivation || !host.Input.TryDequeueActivation(out input)) { break; }
            }
            else
            {
                if (host.Input.HasKeyboardContextAtHead && host.KeyboardPopup is { IsRouteSuspended: true } suspended)
                {
                    host.Input.TransferKeyboardPrefixTo(suspended);
                }

                if (!host.Input.TryDequeue(out input)) { break; }
            }

            var before = input.KeyboardTarget(host) == host ? host.CurrentReceiverContext : null;
            switch (input.Kind)
            {
                case WindowInputKind.CloseRequested:
                    host.RequestCloseFromSystem();
                    break;
                case WindowInputKind.ActivationChanged:
                    host.ApplyActivation(input.Active, input.ActivationRecipient);
                    break;
                case WindowInputKind.Placed:
                    host.Popup?.ApplyPlaced(host, input.Placed, input.PlacementRevision);
                    break;
                case WindowInputKind.Dismissed:
                    host.Popup?.ApplyDismissed(input.PopupRefusal);
                    break;
                case WindowInputKind.ToolboxDrag:
                    DeliverToolboxInput(host, input.Drag);
                    break;
                case WindowInputKind.TextDeliveryEnd:
                    input.TextDelivery?.Retire();
                    break;
                default:
                    Route(host, input);
                    break;
            }

            host.FinishReceiverTurn(before);
        }

        if (host.IsRouteSuspended && host.KeyboardPopup is { } popup)
        {
            host.Input.TransferKeyboardPrefixTo(popup);
        }
    }

    private void DeliverToolboxInput(WindowHost host, DragInput input)
    {
        Boundary.Run(new PostedWork(() =>
        {
            if (input.Data.Toolbox is not { } toolbox) { return default; }
            if (input.Kind == DragInputKind.Drop) { toolbox.Deliver(host, input.Position, input.Arrival); }
            else { toolbox.Observe(host, input); }
            return default;
        }));
    }

    internal void RouteWheelContinuation(WindowHost host, in WheelInput input) =>
        Route(host, new WindowInput { Kind = WindowInputKind.Wheel, Wheel = input });

    // The input event boundary of section 26: a routed handler throwing synchronously ends its route like one throwing after
    // an await, and the exception is reported the same way; the router has already ended the route.
    private void Route(WindowHost host, in WindowInput input)
    {
        ValueTask route;
        var queue = host.Input;
        var target = input.KeyboardTarget(host);
        if (target != host && target.Root.Host == target)
        {
            ApplyPendingConfiguration(target);
        }

        host = target;
        if (input.IsReceiverKeyboard && !ReceivesKeyboard(host, input))
        {
            return;
        }

        var router = host.Root.Router;
        try
        {
            route = router.RouteAsync(input, queue);
        }
        catch (Exception exception)
        {
            Boundary.ReportCaught(exception);
            return;
        }

        if (route.IsCompletedSuccessfully)
        {
            _ = route.AsTask();
            return;
        }

        // A route that handed its surface over while running, as starting a drag does, holds no input; the handler's task
        // is still observed as its own turn.
        var id = router.StartedRoute;
        if (router.IsCurrent(id))
        {
            host.SuspendedRoute = id;
        }

        Boundary.Observe(ResumeAfterAsync(host, route, id));
    }

    private static bool ReceivesKeyboard(WindowHost host, in WindowInput input)
    {
        if (host.Root.Host != host || !host.Root.HoldsKeyboard) { return false; }
        if (input.KeyboardTextLifetime is { } lifetime) { return host.Root.ReceivesTextInputLifetime(lifetime); }
        if (input.TextDelivery is { } sequence) { return sequence.CanDeliver(host); }
        return input is not { Kind: WindowInputKind.KeyboardKey, KeyboardContext.IsSnapshot: true } ||
            host.Root.ReceivesTextInputRevision(input.KeyboardRevision);
    }

    private async ValueTask ResumeAfterAsync(WindowHost host, ValueTask route, int id)
    {
        try
        {
            await route;
        }
        finally
        {
            // A failed route ends like a completed one; its exception reaches the boundary through the observed task.
            host.ReleaseRoute(id);
            Wake();
        }
    }

    private bool HasProcessableEvents()
    {
        foreach (var host in _hosts)
        {
            if (host.Graphics is null && host.IsConfigured && host.IsDisplayReady && host.Root.NeedsFrame)
            {
                return true;
            }

            if (host.HasDragRefusals || host.HasProcessableInput)
            {
                return true;
            }
        }

        return false;
    }

    private Text.FontRegistry CreateFonts()
    {
        var services = Platform.Services;
        var registry = new Text.FontRegistry(services, File.ReadAllBytes);
        foreach (var (family, face, data) in _applicationFonts) { registry.AddFont(family, face, data); }
        _applicationFonts.Clear();
        return registry;
    }

    /// <summary>Wakes the loop so it processes newly available work.</summary>
    internal void Wake() => _platform?.Wake();

    private async ValueTask<bool> ReportAsync(Exception exception)
    {
        if (exception is ResourceUnavailableException { IsFrameworkFailure: true } unavailable)
        {
            _resourceError ??= unavailable;
            return true;
        }

        var args = new ApplicationExceptionEventArgs(exception);
        await _unhandledException.RaiseAsync(this, args);
        return args.Handled;
    }

    private sealed class PlatformEvents(Application application) : IPlatformEvents
    {
        public void AppearanceChanged(SystemAppearance appearance) => InvalidateWindowStyles();

        public void ScrollBarStyleChanged() => InvalidateWindowStyles();

        public bool TryQuitShortcut(bool isRepeat)
        {
            if (!application.QuitOnMacCommandQ) { return false; }
            if (!isRepeat) { application.Dispatcher.Post(application.Exit); }
            return true;
        }

        private void InvalidateWindowStyles()
        {
            foreach (var host in application._hosts)
            {
                host.Root.Root.Invalidate(Affects.Inherited | Affects.Paint);
            }
        }

        public void ConnectionLost(PlatformException error) => application._connectionError ??= error;

        public long? RunPassInsideNativeModalLoop()
        {
            application.RunManagedPass();
            return application.ShouldContinueRunning ? application.Timers.NextDeadline : null;
        }
    }
}
