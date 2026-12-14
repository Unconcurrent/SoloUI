using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>
/// Routes one surface's input per section 7: hit testing, the route from the target toward the root, pointer capture,
/// hover with enter and leave, keyboard focus and Tab, and the default actions that run after a route.
/// </summary>
/// <remarks>
/// <para>
/// The surface delivers one routed event at a time, so one argument object per kind is reused, and a route whose handlers
/// all complete synchronously allocates nothing.
/// </para>
/// <para>
/// Handlers can change the tree, and suspended ones can resume after anything else happened, so every delivery, capture and
/// default action checks the live tree at that moment rather than trusting what was computed earlier. Every route ends
/// through <see cref="EndRoute"/>, whether it completes or fails; a failure ends the raise, skipping later handlers,
/// bubbling and default actions.
/// </para>
/// </remarks>
internal sealed partial class InputRouter
{
    private static int HoverRestartLimit => 3;

    private readonly SurfaceRoot _surface;
    private PointerEventArgs _pointerArgs;
    private WheelEventArgs _wheelArgs = new();
    private KeyEventArgs _keyArgs = new();
    private readonly List<Control> _route = new(16);
    private List<Control> _hoverPath = new(16);
    private bool _altAlone;
    private List<Control> _nextHoverPath = new(16);
    private PointF[] _points = new PointF[16];
    private int _pointCount;
    private PointF _lastPointer;
    private PointerButtons _lastButtons;
    private KeyModifiers _lastModifiers;
    private long _lastTimestamp;
    private Cursor _shownCursor = Cursor.Arrow;
    private Cursor _capturedCursor = Cursor.Arrow;
    private bool _pointerInside;
    private bool _refreshQueued;

    // Counts capture starts and ends, so a delivery that resumes after an await can tell its gesture is over.
    private int _gesture;
    private int _pointerFocusEpoch;
    private WindowHost? _routeHost;
    private WindowInputKind _kind;
    private InputOrigin _pressOrigin;

    // Identifies the route in progress; a suspended route resuming after a newer one started, or after its surface was
    // retired, leaves the router's state alone.
    private bool _deliveredToDesigner;
    private DesignSurface? _routeDesigner;
    private InvocationContext _shortcutInvocation;
    private int _routeId;

    // The route in progress: its phase, the position inside the phase and what the phases need.
    private RoutePhase _phase;
    private int _step;
    private PointerInput _pointer;
    private PointerRouteKind _pointerKind;
    private KeyInput _key;
    private bool _hoverOnly;
    private int _hoverRestarts;

    public InputRouter(SurfaceRoot surface)
    {
        _surface = surface;
        _pointerArgs = new PointerEventArgs(surface.Root);
        _dragArgs = new DragEventArgs(surface.Root);
    }

    private enum RoutePhase
    {
        Done,
        Leave,
        Enter,
        PointerTarget,
        PointerRoute,
        PointerDefaults,
        PointerFinish,
        KeyFinish,
        WheelRoute,
        KeyRoute,
        KeyDefaults,
        DragLeave,
        DragEnter,
        DragRoute,
        DragDefaults,
        NativeAction,
    }

    /// <summary>Gets the identity of the route the last <see cref="RouteAsync"/> started.</summary>
    public int StartedRoute { get; private set; }

    /// <summary>Gets whether <paramref name="route"/> is still the current route, on the surface it started on.</summary>
    public bool IsCurrent(int route) => route == _routeId && _surface.Host is { Native: not null } host &&
        host == _routeHost && _routeDesigner == _surface.Owner.ActiveDesignSurface;

    /// <summary>Gets the control holding pointer capture, if any.</summary>
    public Control? Capture { get; private set; }

    /// <summary>Routes one input event, completing when its handlers, bubbling and default actions are done.</summary>
    /// <remarks>
    /// The route runs as synchronous steps and switches to an asynchronous continuation only when a delivery suspends, so a
    /// route whose handlers all complete synchronously allocates nothing in any build configuration.
    /// </remarks>
    public ValueTask RouteAsync(in WindowInput input, WindowInputQueue queue)
    {
        // The route belongs to the surface it started on; a window closed and shown again meanwhile has a new one.
        _routeHost = _surface.Host;
        var started = ++_routeId;
        StartedRoute = started;
        _kind = input.Kind == WindowInputKind.KeyboardKey ? WindowInputKind.Key : input.Kind;
        _deliveredToDesigner = false;
        _routeDesigner = _surface.Owner.ActiveDesignSurface;
        switch (_kind)
        {
            case WindowInputKind.Pointer:
                TrackPopupPress(input.Pointer);
                BeginRoutedPointer(in input, queue);
                break;
            case WindowInputKind.Touch:
                RouteTouch(in input.Touch);
                return default;
            case WindowInputKind.Wheel:
                BeginRoutedWheel(in input.Wheel);
                break;
            case WindowInputKind.Key:
                if (input.Key.IsDown) { CancelScrollMomentum(); }
                if (input.Key.IsDown && input.Key.Key == Key.Escape) { _surface.TextSelection.CancelHeldDrag(); }
                if (input.Key is { IsDown: true, Key: Key.Escape, IsRepeat: false })
                {
                    RetireTouches(root: null).ThrowIfAny();
                    if (!IsCurrent(started)) { return default; }
                }
                if (CancelClaimedDrag(input.Key))
                {
                    return default;
                }

                BeginKey(input.Key, input.TextDelivery);
                break;
            case WindowInputKind.HoverRefresh:
                _refreshQueued = false;
                if (!BeginRefresh())
                {
                    return default;
                }

                break;
            case WindowInputKind.PointerCaptureLost:
                ReleaseCapture();
                return default;
            case WindowInputKind.PointerPressRetired:
                var (press, button, hasHeldButtons) = input.RetiredPress;
                SettleTransferredPress(press, button, hasHeldButtons, finish: true, completed: false).ThrowIfAny();
                return default;
            case WindowInputKind.HeldTextDrag:
                return _surface.TextSelection.Gesture.HoldElapsed(this, input.HeldTextGesture, _lastPointer);
            case WindowInputKind.TextInput:
                _surface.DeliverTextInput(input, queue);
                return default;
            case WindowInputKind.KeyboardText:
                _surface.DeliverKeyboardText(queue.Committed(input));
                return default;
            case WindowInputKind.Drag:
                if (input.Drag.Arrival is { Refused: true } ||
                    (input.Drag.Kind == DragInputKind.Leave && input.Drag.Session != _dragSession))
                {
                    return default;
                }

                BeginDrag(input.Drag);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(input), input.Kind, "Not a routed input event.");
        }

        return started == _routeId ? Drive() : default;
    }

    /// <summary>Forgets every reference into a subtree being detached: capture and hover.</summary>
    public CleanupFailures Forget(Control root)
    {
        _wheelInertia?.Forget(root);
        _touchPanMomentum?.Forget(root);
        // Every step runs even when a capture or candidate callback throws; the failures follow afterwards.
        var failures = default(CleanupFailures);
        failures.Add(RetireTouches(root));
        if (Capture is { } captured && IsInside(captured, root))
        {
            failures.Add(ReleaseCaptureCapturing());
        }

        ClearHovered(_hoverPath, root);
        ClearHovered(_nextHoverPath, root);
        failures.Capture((Router: this, Root: root), static state => state.Router.RevalidateDragAcceptance(state.Root));
        ForgetDrag(root);
        failures.Add(RevalidateCandidates(root));
        if (_phase is not (RoutePhase.Leave or RoutePhase.Enter))
        {
            // Outside a hover phase no step indexes the path, so the detached controls leave it now.
            for (var index = _hoverPath.Count - 1; index >= 0; index--)
            {
                if (IsInside(_hoverPath[index], root))
                {
                    _hoverPath.RemoveAt(index);
                }
            }
        }

        return failures;
    }

    /// <summary>Returns the deepest visible control under <paramref name="position"/>, topmost first, within clips.</summary>
    public Control? HitTest(PointF position)
    {
        if (!_surface.AcceptsInput)
        {
            return null;
        }

        if (_surface.Root is Window window && window.ResizeEdgesAt(position) != Edges.None)
        {
            return window;
        }

        return HitTestWithin(_surface.Root, position);
    }

    // Reuses the routed hit rules when a control needs to distinguish parts within its own bounds.
    internal Control? HitTestWithin(Control root, PointF position) => HitTest(root, PhysicalPoint(position));

    /// <summary>
    /// Ends everything tied to the native surface that is going away, as when the window closes but its controls live on:
    /// presses and capture without activating, hover without delivering, and the pending hover refresh. A delivery still
    /// suspended then finds its gesture over, and a later surface starts clean.
    /// </summary>
    public CleanupFailures RetireSurface()
    {
        var failures = CancelPresses();
        ForgetPresses();

        // Every gesture and route of the old surface is over, captured or not; a suspended route resumes into nothing.
        _gesture++;
        _routeId++;
        _phase = RoutePhase.Done;
        _route.Clear();

        // A suspended handler of the old surface keeps its argument objects and positions until it completes, so the next
        // surface routes with its own and never overwrites what the old handler reads.
        _pointerArgs = new PointerEventArgs(_surface.Root);
        _wheelArgs = new WheelEventArgs();
        _keyArgs = new KeyEventArgs();
        _points = new PointF[_points.Length];
        foreach (var control in _hoverPath)
        {
            control.SetFlags(InteractionFlags.Hovered, on: false);
        }

        foreach (var control in _nextHoverPath)
        {
            control.SetFlags(InteractionFlags.Hovered, on: false);
        }

        if (_phase is not (RoutePhase.Leave or RoutePhase.Enter))
        {
            _hoverPath.Clear();
            _nextHoverPath.Clear();
        }

        _pointerInside = false;
        _refreshQueued = false;
        _shownCursor = Cursor.Arrow;
        ForgetDrag(null);
        failures.Add(ForgetCandidates());
        return failures;
    }

    /// <summary>Releases capture held by a control that can no longer take input, ending its press.</summary>
    public CleanupFailures RevalidateCapture()
    {
        RevalidateScrollMomentum();
        var failures = default(CleanupFailures);
        failures.Add(RetireTouches(null, onlyInvalid: true));
        if (Capture is { CanTakeInput: false })
        {
            failures.Add(ReleaseCaptureCapturing());
        }

        failures.Add(RevalidateCandidates(null));
        return failures;
    }

    /// <summary>
    /// Moves the live pointer gesture to <paramref name="owner"/>, an activation's control, when the current capture holder
    /// is the owner or inside it and the owner can take input, so a composed control owns its whole gesture.
    /// </summary>
    /// <param name="owner">The activation's control.</param>
    /// <param name="gesture">The gesture the pressing event belongs to.</param>
    /// <returns><see langword="false"/> when no live gesture belongs to the owner, as after capture ended during an await.</returns>
    public bool TryTakeCapture(Control owner, int gesture)
    {
        // A gesture a drag candidate claimed belongs to it; an activation can no longer take it.
        if (gesture != _gesture || _claimed is not null || Capture is not { } holder || !owner.CanTakeInput
            || !IsInside(holder, owner))
        {
            return false;
        }

        // The holder had no press of its own, or it would have handled the press first; the kept cursor stays.
        Capture = owner;
        if (holder != owner)
        {
            // A gesture another control takes over later is no longer a click; an ancestor's activation taking the press
            // while it is routed keeps the click sequence, so double clicks reach text inside clickable items.
            if (_pointerKind != PointerRouteKind.Down || _phase != RoutePhase.PointerRoute)
            {
                ForgetClicks();
            }

            holder.EndCapture(_surface);
        }

        return true;
    }

    private static bool IsInside(Control control, Control root)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (current == root)
            {
                return true;
            }
        }

        return false;
    }

    private static void ClearHovered(List<Control> path, Control root)
    {
        foreach (var control in path)
        {
            if (IsInside(control, root))
            {
                control.SetFlags(InteractionFlags.Hovered, on: false);
            }
        }
    }

    private DeliveryStamp Stamp => new(_surface, _routeId);

    // A precomputed route never authorizes input to a control that left this surface, was hidden or disabled meanwhile.
    private bool CanReceive(Control control) => control.Surface == _surface && control.CanTakeInput;

    private void BeginPointer(PointerInput input, ReadOnlySpan<PointF> intermediate)
    {
        BeginHistoryPointer(input);
        if (input.Kind is PointerInputKind.Down or PointerInputKind.Leave) { CancelScrollMomentum(); }
        if (input.Kind is PointerInputKind.Down or PointerInputKind.Leave) { _surface.TextSelection.CancelHeldDrag(); }
        // Section 19: a press in a popup closes the popups opened from it, and a press in a window, outside every popup,
        // closes the window's popups that grab input.
        if (input.Kind == PointerInputKind.Down)
        {
            DismissPopupsForPress(input.OutsideSurface ? null : HitTest(input.Position), input.Position,
                input.OutsideSurface ? PointerButton.None : input.Button);
        }

        if (input.Kind is PointerInputKind.Move or PointerInputKind.Enter)
        {
            ForgetClicksAfterMove(input.Position, input.Kind == PointerInputKind.Move ? intermediate : default);
        }

        _pointer = input;
        _lastPointer = input.Position;
        _lastButtons = input.Buttons;
        _lastModifiers = input.Modifiers;
        _lastTimestamp = input.Timestamp;
        _hoverRestarts = 0;
        CopyPoints(input.Kind == PointerInputKind.Move ? intermediate : default);
        if (input.Kind == PointerInputKind.Leave)
        {
            _pointerInside = false;
            _surface.Owner.ActiveDesignSurface?.ToolboxPointerLeft?.Invoke();
            _surface.Owner.ActiveDesignSurface?.ToolboxPopupPointerLeft?.Invoke(_surface);
            if (Capture is null)
            {
                BeginHover(null, hoverOnly: true);
                return;
            }

            _phase = RoutePhase.Done;
            return;
        }

        _pointerInside = !input.OutsideSurface;
        if (Capture is null)
        {
            BeginHover(PointerHitAt(input.Position), hoverOnly: input.Kind == PointerInputKind.Enter);
            return;
        }

        _phase = input.Kind == PointerInputKind.Enter ? RoutePhase.Done : RoutePhase.PointerTarget;
    }

    // The new hover path runs from the nearest enabled control under the pointer to the root; disabled controls get no
    // enter or leave, since a disabled control absorbs input without receiving it.
    private void BeginHover(Control? hit, bool hoverOnly)
    {
        _nextHoverPath.Clear();
        for (var control = hit is null ? null : FirstEnabled(hit); control is not null; control = control.Parent)
        {
            _nextHoverPath.Add(control);
        }

        _hoverOnly = hoverOnly;
        _pointerArgs.Reset(_lastPointer, PointerButton.None, _lastButtons, _lastModifiers, _lastTimestamp, _points, 0, _gesture);
        _phase = RoutePhase.Leave;
        _step = 0;
    }

    private void BeginKey(KeyInput input, TextInputDeliverySequence? textDelivery)
    {
        _key = input;
        NotifyPointerModifiers(input);
        var presenter = _surface.KeyboardRecipient ?? _surface.Root;
        BuildRoute(presenter);
        CaptureHistoryKey(presenter);
        _keyArgs.Reset(input.Key, input.PhysicalKey, input.IsRepeat, input.Modifiers, input.Timestamp,
            _surface.FocusEpoch, textDelivery, isDown: input.IsDown, textKey: input.TextKey,
            nativeClipboard: input.NativeDefault is { Clipboard: true } clipboard ? clipboard : null);
        _phase = RoutePhase.KeyRoute;
        _step = 0;
        _shortcutInvocation = CaptureInvocation(presenter, InvocationKind.Shortcut);
    }

    // Runs steps until the route ends, or until a delivery suspends, then continues asynchronously from there. A delivery
    // that throws ends the route here too, once; the delivery's exception comes first, then any failure of ending the route
    // (section 26), all reaching the event boundary together.
    private ValueTask Drive()
    {
        var routeId = _routeId;
        var failures = default(CleanupFailures);
        try
        {
            SettleContinuingPointerRoute(finish: false).ThrowIfAny();
            while (routeId == _routeId)
            {
                var pending = Step(out var done);
                if (done)
                {
                    break;
                }

                if (!pending.IsCompletedSuccessfully)
                {
                    return DriveLaterAsync(pending, routeId);
                }

                _ = pending.AsTask();
            }

            // A delivery that closed the window synchronously retired this route; the retirement already cleaned up.
            if (routeId == _routeId)
            {
                failures.Add(EndRouteCapturing(failed: false));
            }
        }
        catch (Exception failure)
        {
            failures.Add(failure);
            if (routeId == _routeId)
            {
                failures.Add(EndRouteCapturing(failed: true));
            }
        }

        failures.ThrowIfAny();
        return default;
    }

    private async ValueTask DriveLaterAsync(ValueTask pending, int routeId)
    {
        var failures = default(CleanupFailures);
        try
        {
            await pending;
            while (routeId == _routeId)
            {
                var next = Step(out var done);
                if (done)
                {
                    break;
                }

                await next;
            }

            // Edge case: the surface was retired, or another surface of this window routes now; this route is over.
            if (routeId == _routeId)
            {
                failures.Add(EndRouteCapturing(failed: false));
            }
        }
        catch (Exception failure)
        {
            failures.Add(failure);
            if (routeId == _routeId)
            {
                failures.Add(EndRouteCapturing(failed: true));
            }
        }

        failures.ThrowIfAny();
    }

    // The one end of every route. A route ended inside a hover phase still commits the hover path, so the flags match it.
    // A failed route skips activation and default actions, but a gesture the input really ended still ends: the last
    // button's release ends capture and its press, and a Space release ends a Space press, without activating.
    private void EndRoute(bool failed) => EndRouteCapturing(failed).ThrowIfAny();

    private CleanupFailures EndRouteCapturing(bool failed, bool retiringInputMode = false)
    {
        if (_phase is RoutePhase.Leave or RoutePhase.Enter)
        {
            CommitHover();
        }

        var phase = _phase;
        _phase = RoutePhase.Done;
        _shortcutInvocation = default;
        _historyKeyTarget = default;
        _historyPointerTarget = default;
        _historyRelease = default;
        _route.Clear();
        if (_kind == WindowInputKind.Key) { _keyArgs.ClearTextDelivery(); }
        _nativeOrigin = InputOrigin.None;
        _nativeAction = null;
        var failures = default(CleanupFailures);
        if (_kind == WindowInputKind.Wheel)
        {
            failures.Capture((this, failed), static state => state.Item1.EndWheel(state.failed));
        }
        if (_kind == WindowInputKind.Drag)
        {
            failures.Capture((Router: this, phase, failed, retiringInputMode), static state =>
                state.Router.EndDragRoute(state.phase, state.failed, state.retiringInputMode));
        }

        if (failed && phase is RoutePhase.PointerRoute or RoutePhase.PointerDefaults or RoutePhase.PointerFinish
            && _pointerKind == PointerRouteKind.Up && !CaptureHasHeldButtons)
        {
            failures.Add(ReleaseCaptureCapturing(completed: !retiringInputMode));
        }
        else if (failed && phase is RoutePhase.KeyRoute or RoutePhase.KeyDefaults or RoutePhase.KeyFinish && !_key.IsDown
            && _key.Key == Key.Space)
        {
            failures.Add(SurfaceRoot.CancelKeyPressesLeaving(_surface.FocusedControl, keep: null));
        }

        failures.Add(SettleContinuingPointerRoute(finish: true));
        failures.Add(ResolveCursorCapturing());
        failures.Capture((this, failed), static state => state.Item1.NotifyToolTip(state.failed));
        return failures;
    }

    // One step: at most one delivery, whose task is returned; phases without a delivery advance and return a completed task.
    private ValueTask Step(out bool done)
    {
        done = false;
        using var execution = EnterExecution(_routeId);

        // A handler may close the window: a route of a retired surface delivers nothing more, even after an await and even
        // when the same window was shown again on a new surface.
        if (!CanDeliver(_routeId))
        {
            _phase = RoutePhase.Done;
        }

        switch (_phase)
        {
            case RoutePhase.Leave:
                return StepLeave();
            case RoutePhase.Enter:
                return StepEnter();
            case RoutePhase.PointerTarget:
                StartPointerRoute();
                return default;
            case RoutePhase.PointerRoute:
                return StepPointerRoute();
            case RoutePhase.PointerDefaults:
                return RunPointerDefaults();
            case RoutePhase.PointerFinish:
                FinishPointerDefaults();
                return default;
            case RoutePhase.KeyFinish:
                _phase = RoutePhase.Done;
                return default;
            case RoutePhase.WheelRoute:
                return StepWheelRoute();
            case RoutePhase.KeyRoute:
                return StepKeyRoute();
            case RoutePhase.KeyDefaults:
                return RunKeyDefaults();
            case RoutePhase.DragLeave:
                return StepDragLeave();
            case RoutePhase.DragEnter:
                return StepDragEnter();
            case RoutePhase.DragRoute:
                return StepDragRoute();
            case RoutePhase.DragDefaults:
                RunDragDefaults();
                return default;
            case RoutePhase.NativeAction:
                return StepNativeAction();
            default:
                done = true;
                return default;
        }
    }

    // Leave goes innermost first; it does not bubble.
    private ValueTask StepLeave()
    {
        while (_step < _hoverPath.Count)
        {
            var control = _hoverPath[_step++];
            if (!_nextHoverPath.Contains(control))
            {
                // A leave balances an earlier enter, so a control still on this surface gets it even when hidden or
                // disabled since, as it closes what the enter opened; it carries no activation.
                control.SetFlags(InteractionFlags.Hovered, on: false);
                if (control.Surface == _surface)
                {
                    return _routeDesigner is null
                        ? control.DeliverPointerAsync(PointerRouteKind.Leave, _pointerArgs, Stamp) : default;
                }
            }
        }

        _phase = RoutePhase.Enter;
        _step = _nextHoverPath.Count - 1;
        return default;
    }

    // Enter goes outermost first; it does not bubble. A control detached, hidden or disabled meanwhile is skipped.
    private ValueTask StepEnter()
    {
        while (_step >= 0)
        {
            var control = _nextHoverPath[_step--];
            if (!_hoverPath.Contains(control) && CanReceive(control))
            {
                control.SetFlags(InteractionFlags.Hovered, on: true);
                return _routeDesigner is null
                    ? control.DeliverPointerAsync(PointerRouteKind.Enter, _pointerArgs, Stamp) : default;
            }
        }

        CommitHover();
        _phase = _hoverOnly ? RoutePhase.Done : RoutePhase.PointerTarget;
        return default;
    }

    // The new path becomes the hover path, without controls that left the surface during the handlers.
    private void CommitHover()
    {
        foreach (var control in _hoverPath)
        {
            if (!_nextHoverPath.Contains(control))
            {
                control.SetFlags(InteractionFlags.Hovered, on: false);
            }
        }

        for (var index = _nextHoverPath.Count - 1; index >= 0; index--)
        {
            if (_nextHoverPath[index].Surface != _surface)
            {
                _nextHoverPath.RemoveAt(index);
            }
        }

        foreach (var control in _nextHoverPath)
        {
            control.SetFlags(InteractionFlags.Hovered, on: true);
        }

        (_hoverPath, _nextHoverPath) = (_nextHoverPath, _hoverPath);
        _nextHoverPath.Clear();
    }

    private bool AcceptsDesignControlInput(DesignSurface design) =>
        _route.Count > 0 && design.AcceptsControlInput?.Invoke(_route[0]) == true;

    private ValueTask StepPointerRoute()
    {
        if (_deliveredToDesigner)
        {
            _phase = RoutePhase.PointerDefaults;
            return default;
        }

        if (_step == 0 && _routeDesigner is { } design && !AcceptsDesignControlInput(design))
        {
            _deliveredToDesigner = true;
            return design.Deliver(_pointerArgs, _surface);
        }

        if (_step < _route.Count && !_pointerArgs.Handled)
        {
            var control = _route[_step++];
            return CanReceive(control) ? control.DeliverPointerAsync(_pointerKind, _pointerArgs, Stamp) : default;
        }

        _phase = RoutePhase.PointerDefaults;
        return default;
    }

    private ValueTask StepKeyRoute()
    {
        if (_deliveredToDesigner)
        {
            _phase = RoutePhase.Done;
            return default;
        }

        if (_step == 0 && _routeDesigner is { } design && !AcceptsDesignControlInput(design))
        {
            _deliveredToDesigner = true;
            return design.Deliver(_keyArgs, _surface);
        }

        if (_step < _route.Count && !_keyArgs.Handled)
        {
            var control = _route[_step++];
            return CanReceive(control) ? control.DeliverKeyAsync(_key.IsDown, _keyArgs, Stamp) : default;
        }

        _phase = RoutePhase.KeyDefaults;
        return default;
    }

    private void StartPointerRoute()
    {
        Control? target;
        if (Capture is { } holder)
        {
            if (!holder.CanTakeInput)
            {
                ReleaseCapture();
                _phase = RoutePhase.Done;
                return;
            }

            UpdateCapturedHover(holder);
            target = holder;
        }
        else
        {
            // Enter and leave handlers may have changed the tree, so the target comes from the live tree. If it no longer
            // matches the hover path just delivered, hover runs again first, a bounded number of times per event.
            target = PointerHitAt(_pointer.Position);
            var head = target is null ? null : FirstEnabled(target);
            if (head != (_hoverPath.Count > 0 ? _hoverPath[0] : null))
            {
                if (_hoverRestarts++ < HoverRestartLimit)
                {
                    BeginHover(target, hoverOnly: false);
                    return;
                }

                // Handlers keep changing the tree under the pointer: the work per event stays bounded, but the real event is
                // never dropped. It goes to the live target, and hover catches up in input order afterwards.
                RequestHoverRefresh();
            }
        }

        // Section 7: a disabled control absorbs the event without receiving it.
        if (target is null || !target.IsEnabledInTree)
        {
            _phase = RoutePhase.Done;
            return;
        }

        _pointerKind = _pointer.Kind switch
        {
            PointerInputKind.Down => PointerRouteKind.Down,
            PointerInputKind.Up => PointerRouteKind.Up,
            _ => PointerRouteKind.Move,
        };
        if (_pointerKind == PointerRouteKind.Down && Capture is null)
        {
            SetCapture(target);
        }

        BuildRoute(target);
        CaptureHistoryPointer(target);
        var count = _pointerKind == PointerRouteKind.Move ? _pointCount : 0;
        var clicks = _pointerKind switch
        {
            PointerRouteKind.Down => CountClick(_pointer),
            PointerRouteKind.Up => ReleaseCount(_pointer.Button),
            _ => 0,
        };
        _pointerArgs.Reset(
            _pointer.Position, _pointer.Button, _pointer.Buttons, _pointer.Modifiers, _pointer.Timestamp, _points, count, _gesture,
            clicks, _pointerKind == PointerRouteKind.Move ? _pointer.DeviceKind : PointerDeviceKind.Unknown, _pointer.OutsideSurface);
        _pointerFocusEpoch = _surface.FocusEpoch;
        _phase = RoutePhase.PointerRoute;
        _step = 0;
        UpdateCaptureButton();
    }

    private void BuildRoute(Control target)
    {
        _route.Clear();
        for (Control? control = target; control is not null; control = control.Parent)
        {
            _route.Add(control);
        }
    }

    private void CopyPoints(ReadOnlySpan<PointF> points)
    {
        if (points.Length > _points.Length)
        {
            _points = new PointF[Math.Max(points.Length, _points.Length * 2)];
        }

        points.CopyTo(_points);
        _pointCount = points.Length;
    }

}
