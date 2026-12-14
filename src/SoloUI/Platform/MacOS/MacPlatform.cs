using System.Runtime.InteropServices;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacPlatform : IPlatform
{
    private const string _appKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string _quartzCore = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";
    private const short _wakeSubtype = 0x534f;
    private const nuint _applicationDefined = 15;

    [ThreadStatic]
    private static MacPlatform? _current;
    private static nint _appKitModule;
    private static nint _quartzModule;
    private static bool _finishedLaunching;
    private readonly List<MacSurface> _surfaces = [];
    private readonly InputRecord[] _input = new InputRecord[64];
    private long _nextOrigin;
    private long _nextDragId;
    private MacDragSource? _drag;
    private bool _applicationActive;
    private readonly MacServices _services;
    private readonly nint _application;
    private readonly nint _runLoopMode;
    private IPlatformEvents? _events;
    private readonly MacWakeSource _wakeSource;
    private nint _turnPool;
    // A disposed platform's last turn pool, popped by the next platform's first wait after an application restart.
    private static nint _abandonedTurnPool;
    private readonly MacNativeTimer _trackingTimer;
    private nint _dispatchWindow;
    private long _deadline;
    private int _alive = 1;
    private bool _insideDispatch;
    private CleanupFailures _callbackFailures;
    private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _notificationFailures = new();

    private MacPlatform(nint application, nint runLoopMode, MacWakeSource wakeSource, MacNativeTimer trackingTimer)
    {
        _application = application;
        _runLoopMode = runLoopMode;
        _wakeSource = wakeSource;
        _trackingTimer = trackingTimer;
        _services = new MacServices(this);
    }

    public TimeProvider Time => TimeProvider.System;
    public SystemAppearance Appearance { get; private set; }
    public Theme ResolveDefaultTheme(SystemAppearance appearance) => MacThemes.ForAppearance(appearance);
    public IPlatformServices Services => _services;
    public TimeSpan DoubleClickTime => TimeSpan.FromSeconds(Number(Class("NSEvent"), Selector("doubleClickInterval")));
    internal static MacPlatform? Current => _current;

    internal static Result<IPlatform, PlatformException> Create()
    {
        if (IsMainThread() == 0 || _current is not null)
        {
            return new(new PlatformException("SoloUI requires the macOS process main thread and one active AppKit backend."));
        }

        if (!LoadFramework(ref _appKitModule, _appKit) || !LoadFramework(ref _quartzModule, _quartzCore))
        {
            return new(new PlatformException("AppKit or QuartzCore could not be loaded."));
        }

        using var scope = new MacAutoreleasePool();
        nint application = Get(Class("NSApplication"), Selector("sharedApplication"));
        nint mode = MacRunLoop.DefaultMode;
        if (application == 0 || mode == 0 || !MacWindowCallbacks.EnsureRegistered() || !MacTextView.EnsureRegistered())
        {
            return new(new PlatformException("AppKit could not create the SoloUI application or window class."));
        }

        nint wakeEvent = OtherEvent(Class("NSEvent"),
            Selector("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"),
            _applicationDefined, default, 0, 0, 0, 0, _wakeSubtype, 0, 0);
        var wake = MacWakeSource.Create(application, mode, wakeEvent);
        if (!wake.IsSuccess) { return new(wake.Error); }
        bool transferred = false;
        try
        {
            var tracking = MacNativeTimer.Create();
            if (!tracking.IsSuccess) { return new(tracking.Error); }
            try
            {
                var platform = new MacPlatform(application, mode, wake.Value, tracking.Value);
                _current = platform;
                transferred = true;
                return new(platform);
            }
            finally
            {
                if (!transferred) { tracking.Value.Dispose(); }
            }
        }
        finally
        {
            if (!transferred) { wake.Value.Dispose(); }
        }
    }

    private static bool LoadFramework(ref nint module, string path) =>
        module != 0 || NativeLibrary.TryLoad(path, out module);

    public void Start(IPlatformEvents events)
    {
        _events = events;
        // Start-up work after this call, such as creating the first window, runs before the first wait. Its pool sits
        // below this scope and is drained by the first wait like any turn's pool. A platform starts once.
        _turnPool = PushPool();
        using var scope = new MacAutoreleasePool();
        if (!_finishedLaunching)
        {
            // A direct executable has no bundle activation policy established by LaunchServices.
            Boolean(_application, Selector("setActivationPolicy:"), 0);
            Send(_application, Selector("finishLaunching"));
            _finishedLaunching = true;
        }
        Appearance = MacAppearance.Read(_application);
        ObservePlatformChanges();
        ThrowCallbackFailures();
    }

    internal void RecordCallbackFailure(Exception exception)
    {
        _callbackFailures.Add(exception);
        Wake();
    }

    internal void PostNotificationFailure(Exception exception)
    {
        _notificationFailures.Enqueue(exception);
        Wake();
    }

    internal void RequestApplicationActivation()
    {
        if (OperatingSystem.IsMacOSVersionAtLeast(14)) { Send(_application, Selector("activate")); }
        else { Send(_application, Selector("activateIgnoringOtherApps:"), (nint)0); }
    }

    // The managed pass between two waits runs outside any AppKit loop, so each turn gets its own autorelease pool,
    // drained when the next wait begins. Without it, everything AppKit autoreleases during the pass is never freed.
    // After a restart the previous platform's pool is older than this platform's start-up pool, and popping it pops both.
    public void Wait(long deadline)
    {
        nint abandoned = Interlocked.Exchange(ref _abandonedTurnPool, 0);
        nint previous = abandoned != 0 ? abandoned : _turnPool;
        _turnPool = 0;
        if (previous != 0) { PopPool(previous); }
        try { WaitForWork(deadline); }
        finally
        {
            if (Volatile.Read(ref _alive) != 0) { _turnPool = PushPool(); }
        }
    }

    private void WaitForWork(long deadline)
    {
        using var scope = new MacAutoreleasePool();
        ThrowCallbackFailures();
        ResetMenuTracking();
        ReleaseRetiredWebViews();
        bool pending = _services.PumpPanels() | HasWebViewWork;
        ThrowCallbackFailures();
        long wakeDeadline = deadline;
        foreach (var surface in _surfaces)
        {
            pending |= surface.HasPendingDelivery;
            wakeDeadline = Math.Min(wakeDeadline, surface.BufferRetry);
        }
        nint dateClass = Class("NSDate");
        nint now = Get(dateClass, Selector("distantPast"));
        nint expiration = pending ? now : Expiration(dateClass, wakeDeadline);
        _deadline = deadline;
        _insideDispatch = true;
        try
        {
            PumpDrag();
            for (nint nativeEvent = Pull(expiration); nativeEvent != 0; nativeEvent = Pull(now))
            {
                RestoreAboutOwnerKey();
                if (Get(nativeEvent, Selector("type")) == (nint)_applicationDefined
                    && Get(nativeEvent, Selector("subtype")) == _wakeSubtype)
                {
                    continue;
                }
                Dispatch(nativeEvent);
                ThrowCallbackFailures();
            }
        }
        finally
        {
            _insideDispatch = false;
        }

        ThrowCallbackFailures();
        _services.PumpPanels();
        ObserveApplicationActivation();
        DeliverWindowCycle();
        RestoreDisplayPlacement();
        DeliverSurfaces();
        DeliverScrollBarStyle();
        var appearance = MacAppearance.Read(_application);
        if (appearance == Appearance) { return; }
        Appearance = appearance;
        _events?.AppearanceChanged(appearance);
    }

    private nint Pull(nint expiration)
    {
        nint nativeEvent = NextEvent(_application, Selector("nextEventMatchingMask:untilDate:inMode:dequeue:"),
            nuint.MaxValue, expiration, _runLoopMode, 1);
        ThrowCallbackFailures();
        return nativeEvent;
    }

    private nint Expiration(nint dateClass, long deadline) => deadline == long.MaxValue
        ? Get(dateClass, Selector("distantFuture"))
        : Get(dateClass, Selector("dateWithTimeIntervalSinceNow:"),
            Math.Max(0, Time.GetElapsedTime(Time.GetTimestamp(), deadline).TotalSeconds));

    private void Dispatch(nint nativeEvent)
    {
        int type = (int)Get(nativeEvent, Selector("type"));
        if (type == 10 && TryQuitShortcut(nativeEvent)) { return; }
        var surface = Find(type is >= 10 and <= 12 ? Get(_application, Selector("keyWindow")) : Get(nativeEvent, Selector("window")));
        if (type == 10 && surface is MacWindow windowToCycle && TryWindowCycle(windowToCycle, nativeEvent)) { return; }
        if (surface is not null && type is >= 1 and <= 12 or >= 18 and <= 38 &&
            (surface.TopLevel is MacWindow { IsModalBlocked: true } || _services.IsPanelBlocking(surface)))
        {
            return;
        }
        // An admitted web view receives its input from AppKit alone, so SoloUI ancestors never preview it.
        var route = RouteWebViewInput(surface, nativeEvent, type);
        if (type is 1 or 3 or 25) { DismissOutside(surface, routedPress: route is WebViewRoute.Ordinary or WebViewRoute.SoloUIOnly); }
        if (route == WebViewRoute.Done) { return; }
        if (type is >= 10 and <= 12 && surface is not null && route != WebViewRoute.NativeOnly)
        {
            surface.Deliver();
            if (surface.DispatchInput(nativeEvent, type) && route != WebViewRoute.Both) { return; }
        }
        if (route != WebViewRoute.SoloUIOnly && SendToAppKit(surface, nativeEvent, type, route)) { return; }
        if (route is WebViewRoute.NativeOnly or WebViewRoute.Both) { return; }
        if (surface is not null && IsLive(surface))
        {
            surface.Deliver();
            if (!ContinueOpeningPress(surface, nativeEvent, type)) { surface.DispatchInput(nativeEvent, type); }
        }
    }

    // Returns true when a press began a native caption drag, which ends the event here.
    private bool SendToAppKit(MacSurface? surface, nint nativeEvent, int type, WebViewRoute route)
    {
        BeginTracking(type is 1 or 3 or 25 ? surface : _drag?.Surface);
        try
        {
            Send(_application, Selector("sendEvent:"), nativeEvent);
            if (type == 1 && route == WebViewRoute.Ordinary && surface is MacWindow window && IsLive(window) &&
                window.TryDragHostedCaption(nativeEvent))
            {
                DismissOutside(surface);
                return true;
            }
            return false;
        }
        finally { EndTracking(); }
    }

    private bool TryQuitShortcut(nint nativeEvent)
    {
        if (_events is not { } events ||
            MacKeys.Modifiers((nuint)Get(nativeEvent, Selector("modifierFlags"))) != KeyModifiers.Meta) { return false; }

        var characters = Get(nativeEvent, Selector("characters"));
        return Get(characters, Selector("length")) == 1 &&
            (char)Get(characters, Selector("characterAtIndex:"), (nuint)0) is 'q' or 'Q' &&
            events.TryQuitShortcut(Boolean(nativeEvent, Selector("isARepeat")) != 0);
    }

    private bool ContinueOpeningPress(MacSurface source, nint nativeEvent, int type)
    {
        if (type is not (2 or 6)) { return false; }
        var location = Point(nativeEvent, Selector("locationInWindow"));
        var screen = Point(source.NativeWindow, Selector("convertPointToScreen:"), location);
        for (int index = _surfaces.Count - 1; index >= 0; index--)
        {
            if (_surfaces[index] is not MacPopup popup || popup.OpeningPress == InputOrigin.None
                || (popup.Owner != source && !popup.ContainsShowing(source))) { continue; }

            var local = Point(popup.NativeWindow, Selector("convertPointFromScreen:"), screen);
            InputOrigin continuing = type == 2 ? popup.OpeningPress : default;
            var buttons = popup.Owner.HeldButtons;
            if (type == 2) { buttons &= ~PointerButtons.Left; }
            if (!popup.DispatchInput(nativeEvent, type, local, continuing, buttons)) { continue; }
            if (type == 2)
            {
                popup.EndOpeningPress();
                popup.Owner.RetireOpeningPress();
            }
            return true;
        }
        return false;
    }

    private void ObserveApplicationActivation()
    {
        bool active = Boolean(_application, Selector("isActive")) != 0;
        if (_applicationActive && !active) { DismissOutside(null); }
        _applicationActive = active;
    }

    internal bool IsActiveShowing(MacSurface surface) => Boolean(_application, Selector("isActive")) != 0 &&
        surface.ContainsShowing(Find(Get(_application, Selector("keyWindow"))));

    internal void RestorePopupOwnerKey(MacPopup closing)
    {
        if (Boolean(_application, Selector("isActive")) == 0 ||
            Get(_application, Selector("keyWindow")) != closing.NativeWindow)
        {
            return;
        }

        for (MacSurface? owner = closing.Owner; owner is not null; owner = (owner as MacPopup)?.Owner)
        {
            if (!owner.CanAcceptKeyHandoff) { continue; }
            Send(owner.NativeWindow, Selector("makeKeyWindow"));
            return;
        }
    }

    internal long EventTimestamp(nint nativeEvent)
    {
        double occurred = Number(nativeEvent, Selector("timestamp"));
        // AppKit and .NET's Darwin stopwatch use system uptime. Convert the event's seconds to stopwatch ticks.
        return occurred > 0 && double.IsFinite(occurred)
            ? (long)(occurred * Time.TimestampFrequency) : Time.GetTimestamp();
    }

    internal InputOrigin RememberInput(MacSurface surface)
    {
        long value = ++_nextOrigin;
        var token = new InputOrigin(value);
        _input[(int)((ulong)value % (uint)_input.Length)] = new(token, surface);
        return token;
    }

    internal bool HasPopupAuthority(MacSurface surface, InputOrigin origin)
    {
        var record = _input[(int)((ulong)origin.Token % (uint)_input.Length)];
        return origin != InputOrigin.None && record.Origin == origin && record.Surface == surface && _surfaces.Contains(surface);
    }

    private readonly record struct InputRecord(InputOrigin Origin, MacSurface Surface);

    internal void DispatchWindowCallback(nint window, Action<MacPlatform, MacSurface> callback)
    {
        try
        {
            if (Find(window) is { } surface) { callback(this, surface); }
        }
        catch (Exception failure)
        {
            _callbackFailures.Add(failure);
        }
    }

    internal TResult DispatchSurfaceCallback<TState, TResult>(nint window, TState state,
        Func<MacSurface, TState, TResult> callback, TResult refused)
    {
        try
        {
            return Find(window) is { } surface ? callback(surface, state) : refused;
        }
        catch (Exception failure)
        {
            _callbackFailures.Add(failure);
            return refused;
        }
    }

    private void ThrowCallbackFailures()
    {
        var failures = _callbackFailures;
        _callbackFailures = default;
        while (_notificationFailures.TryDequeue(out var exception)) { failures.Add(exception); }
        failures.ThrowIfAny();
    }

    public void Wake()
    {
        if (Volatile.Read(ref _alive) == 0) { return; }
        if (HasNativeTracking) { _trackingTimer.Wake(); }
        _wakeSource.Signal();
    }

    private bool HasNativeTracking => Volatile.Read(ref _dispatchWindow) != 0 ||
        HasMenuTracking;

    private bool HasMenuTracking => Volatile.Read(ref _menuTracking) != 0 || Volatile.Read(ref _statusMenuTracking) != 0;

    internal void PostWakeEvent() => _wakeSource.PostEvent();

    internal Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> QueueDrag(
        MacSurface surface, DragData data, DragEffects allowed, InputOrigin origin)
    {
        if (_drag is { IsDone: false } || !IsLive(surface) || surface.PressEvent(origin) == 0)
        {
            return new(new PlatformException("AppKit drag requires the initiating held press and no other live drag."));
        }

        _drag = new MacDragSource(surface, data, allowed, origin);
        return new(new ValueTask<Result<DragEffects, PlatformException>>(_drag.Completion.Task));
    }

    private void PumpDrag()
    {
        if (_drag is { IsDone: true }) { _drag = null; }
        if (_drag is { } drag)
        {
            BeginTracking(drag.Surface);
            try { drag.TryStart(); }
            finally { EndTracking(); }
        }
        ThrowCallbackFailures();
    }

    internal MacDragSource? DragFor(MacSurface surface) => _drag?.Surface == surface ? _drag : null;

    internal DragData? LocalDragData(nint view) =>
        _drag is { IsDone: false } drag && view == drag.Surface.View ? drag.Data : null;

    internal DragSessionId NextDragSession() => new(++_nextDragId);

    internal void RunNativePass()
    {
        if (!_insideDispatch || _events is not { } events) { return; }
        DeliverScrollBarStyle();
        long? deadline = events.RunPassInsideNativeModalLoop();
        _deadline = deadline ?? long.MaxValue;
        if (deadline is null) { CancelMenuTracking(); }
        if (HasNativeTracking) { ScheduleTracking(); }
    }

    private void BeginTracking(MacSurface? surface)
    {
        Volatile.Write(ref _dispatchWindow, surface?.NativeWindow ?? 0);
        // Work posted before this handoff may have signalled only the default mode.
        if (surface is not null) { _trackingTimer.Wake(); }
    }

    private void EndTracking()
    {
        if (Interlocked.Exchange(ref _dispatchWindow, 0) != 0 && !HasNativeTracking) { _trackingTimer.Park(); }
    }

    private void ScheduleTracking()
    {
        long deadline = Math.Min(_deadline, Find(_dispatchWindow)?.BufferRetry ?? long.MaxValue);
        if (HasMenuTracking)
        {
            long now = Time.GetTimestamp();
            foreach (var surface in _surfaces)
            {
                deadline = Math.Min(deadline, surface.HasPendingDelivery ? now : surface.BufferRetry);
            }
        }
        _trackingTimer.Schedule(deadline == long.MaxValue ? double.PositiveInfinity
            : Math.Max(0, Time.GetElapsedTime(Time.GetTimestamp(), deadline).TotalSeconds));
    }

    private void DeliverSurfaces()
    {
        foreach (var surface in _surfaces) { surface.Deliver(); }
        DeliverWebViews();
    }

    internal void TrackingTimerFired()
    {
        _trackingTimer.BeginFiring();
        if (Volatile.Read(ref _alive) == 0) { return; }
        if (!HasMenuTrackingFailure)
        {
            _callbackFailures.Capture(this, static platform =>
            {
                if (platform.HasMenuTracking) { platform.DeliverSurfaces(); }
                else if (platform.Find(platform._dispatchWindow) is { } surface) { surface.Deliver(); }
                else { return; }
                platform.RunNativePass();
            });
        }
        if (HasMenuTrackingFailure)
        {
            _callbackFailures.Capture(this, static platform => platform.CancelMenuTracking());
        }
    }

    private bool HasMenuTrackingFailure => HasMenuTracking &&
        (_callbackFailures.HasFailures || !_notificationFailures.IsEmpty);

    internal void Register(MacSurface surface) => _surfaces.Add(surface);
    internal bool IsLive(MacSurface surface) => _surfaces.Contains(surface);

    internal void Unregister(MacSurface surface)
    {
        _surfaces.Remove(surface);
        if (surface is MacWindow window) { WindowCycleChanged(window); }
        if (_drag is { } drag && drag.Surface == surface)
        {
            drag.Cancel();
            _drag = null;
        }
        _services.Retire(surface);
    }

    internal MacSurface? Find(nint window)
    {
        foreach (var surface in _surfaces)
        {
            if (surface.NativeWindow == window) { return surface; }
        }
        return null;
    }

    internal void DeliverResize(MacSurface surface)
    {
        if (!_insideDispatch || !surface.IsInLiveResize) { return; }
        surface.Deliver();
        RunNativePass();
    }

    public Result<IPlatformWindow, PlatformException> CreateWindow(WindowOptions options, ISurfaceEvents events) =>
        MacWindow.Create(this, options, events);

    public Result<IPlatformPopup, PlatformException> CreatePopup(
        IPlatformSurface owner, in PopupPlacement placement, InputOrigin origin, ISurfaceEvents events) =>
        owner is MacSurface nativeOwner && _surfaces.Contains(nativeOwner)
            ? MacPopup.Create(this, nativeOwner, placement, origin, events)
            : new(new PlatformException("The popup owner has no AppKit showing."));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _alive, 0) == 0) { return; }
        using var scope = new MacAutoreleasePool();
        var failures = _callbackFailures;
        _callbackFailures = default;
        failures.Capture(_wakeSource, static source => source.Dispose());
        failures.Capture(this, static platform => platform.RetireWindowCycle());
        failures.Capture(this, static platform => platform.RetireApplicationMenu());
        ResetMenuTracking();
        failures.Capture(this, static platform => platform.StopObservingPlatformChanges());
        failures.Capture(_trackingTimer, static tracking => tracking.Dispose());
        failures.Capture(_services, static services => services.RetireAllPanels());
        failures.Capture(_services, static services => services.RetireNotifications());
        while (_notificationFailures.TryDequeue(out var exception)) { failures.Add(exception); }
        while (_surfaces.Count != 0)
        {
            failures.Capture(_surfaces[^1], static surface => surface.Dispose());
        }
        failures.Capture(this, static platform => platform.ReleaseRetiredWebViews());
        // Dispose runs inside pools pushed after the last turn's pool, so popping it here would pop those too. An older
        // abandoned pool stays: popping it later pops this one as well.
        Interlocked.CompareExchange(ref _abandonedTurnPool, _turnPool, 0);
        _turnPool = 0;
        _events = null;
        _current = null;
        failures.Add(_callbackFailures);
        _callbackFailures = default;
        failures.ThrowIfAny();
    }
}
