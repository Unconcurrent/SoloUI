using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI;

/// <content>
/// Drag and drop over the surface: the per-session path of controls that accept drops, enter and leave, over and drop
/// bubbling among them, the platform's answers, and drags started from routed pointer handlers.
/// </content>
internal sealed partial class InputRouter
{
    // The controls that really received an enter in this session, in the order they did; only they are owed a leave.
    private readonly List<Control> _entered = new(8);

    // Section 7: each drag event fixes its recipients and their ancestor route before delivery, innermost first, like a
    // pointer route; controls detached or made ineligible meanwhile are skipped, and no event is retargeted.
    private readonly List<Control> _dragRoute = new(8);

    // The entered controls this event leaves, fixed with the route, so the old target's leave comes before any enter.
    private readonly List<Control> _leaving = new(8);
    private DragEventArgs _dragArgs;
    private Control? _lastDragTarget;
    private Control? _effectOwner;
    private int _effectVersion;
    private int _dragId;
    private DragInput _drag;
    private AcceptedDrop _acceptedDrop;
    private TextField? _stockCandidate;
    private TextField? _stockPreview;
    private PointF? _revokedStockPosition;
    private bool _stockDrop;
    private DragSessionId _dragSession;
    private bool _dragging;

    /// <summary>
    /// Starts a drag from <paramref name="source"/>, which must be on the pointer route being delivered while a button is
    /// held. The pointer event counts as handled, capture ends and the session runs between turns.
    /// </summary>
    /// <remarks>
    /// The authority is the delivery itself: <paramref name="e"/> must be this surface's current pointer arguments, which a
    /// handoff or retirement replaces, so a handler resuming after its route ended holds arguments no longer accepted.
    /// </remarks>
    public ValueTask<Result<DragEffects, PlatformException>> StartDrag(
        Control source, PointerEventArgs e, DragData data, DragEffects allowedEffects)
    {
        if ((allowedEffects & ~(DragEffects.Copy | DragEffects.Move | DragEffects.Link)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(allowedEffects), allowedEffects, "Unknown drag effect.");
        }

        if (_dragging)
        {
            throw new InvalidOperationException("Another drag from this window is still running.");
        }

        // Only the live gesture may start a drag: the routed event's gesture still owns capture, the source can still take
        // input and is on that capture's line, so a press already cancelled by disabling, hiding or detaching cannot.
        var gestureLive = Capture is { } holder && _pointerArgs.Gesture == _gesture
            && (IsInside(holder, source) || IsInside(source, holder));
        var inPointerDelivery = _phase == RoutePhase.PointerRoute && _route.Contains(source);
        var inClaim = _phase == RoutePhase.PointerFinish && _offeredCandidate is { } offered &&
            _claimed == offered && offered.Owner == source;
        var live = ReferenceEquals(e, _pointerArgs) && (inPointerDelivery || inClaim)
            && _pointerKind is PointerRouteKind.Down or PointerRouteKind.Move
            && _pointer.Buttons != PointerButtons.None && IsCurrent(_routeId)
            && source.CanTakeInput && gestureLive;
        if (!live || _surface.Host is not { Native: { } surface } host)
        {
            throw new InvalidOperationException("A drag starts only from a pointer handler of the control while a button is held.");
        }

        // The drag continues the press that began this gesture, so that press is its origin.
        var origin = _pressOrigin;
        return StartNativeDrag(host, surface, data, allowedEffects, origin, markPointerHandled: true);
    }

    internal bool TryClaimHeldTextDrag(IDragCandidate candidate, int gesture, InputOrigin origin) =>
        !_dragging && _surface.Owner.ActiveDesignSurface is null && _surface.HoldsKeyboard &&
        Capture == candidate.Owner && _pointerInside && _lastButtons == PointerButtons.Left &&
        origin != InputOrigin.None && _pressOrigin == origin && _leftCapturePress.Origin == origin &&
        _candidateGesture == gesture && _gesture == gesture && _claimed is null && !CrossedThreshold() && ClaimDrag(candidate, gesture);

    internal ValueTask<Result<DragEffects, PlatformException>> StartHeldTextDrag(
        TextSelectionMember candidate, int gesture, InputOrigin origin, int start, string text)
    {
        if (_dragging || _claimed != candidate || Capture != candidate.Control || _gesture != gesture || _pressOrigin != origin ||
            _surface.Host is not { Native: { } surface } host)
        {
            return new(new Result<DragEffects, PlatformException>(DragEffects.None));
        }

        bool nativeMove = surface.SupportsLocalTextMove;
        if ((nativeMove || surface.SupportsLocalTextRotation) && candidate.Control is TextField { ReadOnly: false } field)
        {
            var data = new DragData(text, new TextMoveSource(field, candidate, start, text));
            DragEffects allowed = nativeMove ? DragEffects.Copy | DragEffects.Move : DragEffects.Copy;
            return StartNativeDrag(host, surface, data, allowed, origin, markPointerHandled: false);
        }
        return StartNativeDrag(host, surface, new DragData(text), DragEffects.Copy, origin, markPointerHandled: false);
    }

    private ValueTask<Result<DragEffects, PlatformException>> StartNativeDrag(WindowHost host, IPlatformSurface surface,
        DragData data, DragEffects allowedEffects, InputOrigin origin, bool markPointerHandled)
    {
        if (data.Toolbox?.BindPress(host, origin) == false)
        {
            return new(new Result<DragEffects, PlatformException>(new PlatformException("The toolbox press is no longer available.")));
        }
        HandOffRoute(origin, markPointerHandled);
        if (_surface.Host?.Native != surface)
        {
            return new(new Result<DragEffects, PlatformException>(new PlatformException("The drag surface closed before handoff.")));
        }

        var started = surface.StartDrag(data, allowedEffects, origin);
        if (!started.IsSuccess)
        {
            return new(new Result<DragEffects, PlatformException>(started.Error));
        }

        _dragging = true;
        // The system now follows the finger that was lifted; its contact no longer reaches this router.
        _lifted = null;
        return TrackDragAsync(started.Value, ++_dragId, data.TextMove);
    }

    // Section 5 and 7: a native modal operation completes the routed event that started it at once. The event counts as
    // handled, capture ends, later stages and default actions never run, and the surface's input flows again, so the drag's
    // own events reach this surface while the handler awaits. The handler keeps its argument objects; new routes get new ones.
    private void HandOffRoute(InputOrigin continuingPress = default, bool markPointerHandled = true)
    {
        var handed = _routeId;
        if (markPointerHandled) { _pointerArgs.Handled = true; }
        var failures = ReleaseCaptureCapturing(continuingPress: continuingPress);
        if (handed != _routeId)
        {
            failures.ThrowIfAny();
            return;
        }

        _routeId++;
        _phase = RoutePhase.Done;
        _route.Clear();
        _pointerArgs = new PointerEventArgs(_surface.Root);
        _points = new System.Drawing.PointF[_points.Length];
        _surface.Host?.ReleaseRoute(handed);
        failures.ThrowIfAny();
    }

    // Clears the one-drag flag only for its own drag, so the late completion of a drag from a closed surface never frees
    // a newer one.
    private async ValueTask<Result<DragEffects, PlatformException>> TrackDragAsync(
        ValueTask<Result<DragEffects, PlatformException>> session, int dragId, TextMoveSource? textMove)
    {
        try
        {
            var result = await session;
            if (dragId == _dragId && result.IsSuccess && textMove is not null)
            {
                if (result.Value == DragEffects.Copy) { textMove.ConfirmSealedTransfer(); }
                else if (result.Value == DragEffects.Move) { textMove.ConfirmSealedExternalMove(); }
            }
            return result;
        }
        finally
        {
            textMove?.Retire();
            if (dragId == _dragId)
            {
                _dragging = false;
            }
        }
    }

    /// <summary>Answers the drag over the surface, if any, with no effect, as a modal operation beginning requires.</summary>
    public void RefuseDrag()
    {
        _acceptedDrop = default;
        ShowStockPreview(null);
        if (_dragSession.Token != 0)
        {
            _surface.Host?.Native?.AcceptDrag(_dragSession, DragEffects.None);
        }
    }

    /// <summary>Gets whether <paramref name="control"/> may receive a drag event now: it accepts drops and can take input.</summary>
    public bool CanReceiveDrag(Control control) => control.AllowDrop && CanReceive(control);

    // Revoke a stationary drag's last acceptance as soon as its actual target retires.
    internal void RevalidateDragAcceptance(Control? detaching = null)
    {
        var (session, target, _, stock, _, _, _, _) = _acceptedDrop;
        if (target is not null && (!(stock ? CanReceiveStockDrop(target) : CanReceiveDrag(target))
            || detaching is not null && IsInside(target, detaching)))
        {
            RevokeDragAcceptance(session);
        }
    }

    // A settled frame can change the hit without any native drag motion, including a copied scroll viewport.
    internal void RevalidateStockDragHit()
    {
        var (session, target, _, stock, position, move, _, transfer) = _acceptedDrop;
        if (stock && target is TextField editor && (!TryHitStockDrop(editor, position, out var hit) ||
            move is not null && !(transfer?.CanInsert(editor) ?? CanArrangeStockMove(editor, move, hit.Index))))
        {
            RevokeDragAcceptance(session);
        }
    }

    private void RevokeDragAcceptance(DragSessionId session)
    {
        // An action-change Over at the same point cannot transfer revoked stock ownership.
        if (_acceptedDrop.Stock) { _revokedStockPosition = _acceptedDrop.Position; }
        _acceptedDrop = default;
        ShowStockPreview(null);
        _surface.Host?.Native?.AcceptDrag(session, DragEffects.None);
    }

    private void PrepareDragSession(in DragInput input)
    {
        if (input.Session != _dragSession ||
            input.Kind is DragInputKind.Enter or DragInputKind.Over && input.Position != _revokedStockPosition)
        {
            _revokedStockPosition = null;
        }
        if (input.Session != _dragSession || input.Kind is DragInputKind.Leave or DragInputKind.Drop)
        {
            ShowStockPreview(null);
        }
        _drag = input;
        _dragSession = input.Session;
        _stockDrop = input.Kind == DragInputKind.Drop &&
            (_acceptedDrop.Session == input.Session ? _acceptedDrop.Stock : _revokedStockPosition.HasValue);
        _stockCandidate = null;
    }

    // The route is the accepting path from the nearest enabled control under the pointer to the root, so a disabled
    // control hides the controls it covers, as for the cursor. Entered controls off the route are left before any enter.
    private void BeginDrag(in DragInput input)
    {
        PrepareDragSession(input);
        AimDragScroll(input);
        var drop = input.Kind == DragInputKind.Drop;
        if (drop)
        {
            _routeHost?.BeginDrop(input.Session);
        }

        _lastDragTarget = null;
        _effectOwner = null;
        var timestamp = _surface.Host?.Application.Timestamp ?? 0;
        var effect = drop ? input.DroppedEffect : DragEffects.None;
        var suggested = input.Kind is DragInputKind.Enter or DragInputKind.Over ? input.SuggestedEffect : DragEffects.None;
        var data = drop ? DragData.Announced(input.Data.HasText, input.Data.HasFiles) : input.Data;
        _dragArgs.Reset(data, input.Position, input.AllowedEffects, input.Modifiers, effect, suggested, timestamp, drop);
        _effectVersion = _dragArgs.EffectVersion;
        PruneEntered();
        _dragRoute.Clear();
        _leaving.Clear();
        if (_stockDrop)
        {
            // The admitted editor owns this drop. Authored observers are left after settlement.
            _phase = RoutePhase.DragDefaults;
            return;
        }

        if (input.Kind != DragInputKind.Leave && HitTest(input.Position) is { } hit)
        {
            var first = FirstEnabled(hit);
            if (!drop && ReferenceEquals(first, hit) && hit is TextField field && CanReceiveStockDrop(field))
            {
                _stockCandidate = field;
            }
            for (var control = first; control is not null; control = control.Parent)
            {
                if (control.AllowDrop && control.CanTakeInput)
                {
                    _dragRoute.Add(control);
                }
            }
        }

        if (!CanContinueNegotiatedDrop())
        {
            _dragRoute.Clear();
        }

        for (var index = _entered.Count - 1; index >= 0; index--)
        {
            if (!_dragRoute.Contains(_entered[index]))
            {
                _leaving.Add(_entered[index]);
                _entered.RemoveAt(index);
            }
        }

        _phase = RoutePhase.DragLeave;
        _step = 0;
    }

    // The entered set names current attachments only: a control that left this surface is owed no leave and kept by nothing.
    private void PruneEntered()
    {
        for (var index = _entered.Count - 1; index >= 0; index--)
        {
            if (_entered[index].Surface != _surface)
            {
                _entered.RemoveAt(index);
            }
        }
    }

    // Leave goes to the entered controls the drag no longer covers, the latest entered first. Like a pointer leave it
    // balances a real enter, so it reaches a control still on this surface even when hidden or disabled since.
    private ValueTask StepDragLeave()
    {
        while (_step < _leaving.Count)
        {
            var control = _leaving[_step++];
            if (control.Surface == _surface)
            {
                return control.DeliverDragLeaveAsync(_dragArgs, Stamp);
            }
        }

        _phase = _drag.Kind == DragInputKind.Leave ? RoutePhase.Done : RoutePhase.DragEnter;
        _step = _dragRoute.Count - 1;
        return default;
    }

    // Enter goes outermost first to route controls not entered yet; a control counts as entered once its enter starts.
    private ValueTask StepDragEnter()
    {
        while (_step >= 0 && _drag.Arrival is not { Refused: true } && CanContinueNegotiatedDrop())
        {
            var control = _dragRoute[_step--];
            if (!_entered.Contains(control) && CanReceiveDrag(control))
            {
                _entered.Add(control);
                return DeliverToTarget(control, DragRouteKind.Enter);
            }
        }

        _phase = RoutePhase.DragRoute;
        _step = 0;
        return default;
    }

    // Over and drop bubble along the fixed route until handled, to entered controls that can still receive them.
    private ValueTask StepDragRoute()
    {
        bool canDeliver = CanContinueNegotiatedDrop();
        if (!canDeliver)
        {
            _drag.Arrival?.Refuse();
        }

        while (canDeliver && _step < _dragRoute.Count && !_dragArgs.Handled && _drag.Arrival is not { Refused: true })
        {
            var control = _dragRoute[_step++];
            if (_entered.Contains(control) && CanReceiveDrag(control))
            {
                return DeliverToTarget(control, _drag.Kind == DragInputKind.Drop ? DragRouteKind.Drop : DragRouteKind.Over);
            }
        }

        _phase = RoutePhase.DragDefaults;
        return default;
    }

    // A committed effect belongs to the accepting route and cannot move to another control when native delivery is late.
    private bool CanContinueNegotiatedDrop() =>
        _drag.Kind != DragInputKind.Drop || (_drag.Arrival is null && _drag.DroppedEffect == DragEffects.None) ||
        _routeHost is { DropWasDelivered: true } ||
        (_acceptedDrop.Session == _drag.Session && _acceptedDrop.Effect == _drag.DroppedEffect &&
            _acceptedDrop.Target is { } target && CanReceiveDrag(target) && _dragRoute.Contains(target));

    // Each delivery remembers its target and the effect's assignment count before it, so the control that last chose an
    // effect, even the same value again, is its author.
    private ValueTask DeliverToTarget(Control control, DragRouteKind kind)
    {
        NoteEffect();
        _lastDragTarget = control;
        if (kind == DragRouteKind.Drop)
        {
            _dragArgs.SetDropData(_drag.Data);
            _drag.Arrival?.Start();
            _routeHost?.MarkDropDelivered();
        }

        return control.DeliverDragAsync(kind, _dragArgs, Stamp);
    }

    private void NoteEffect()
    {
        if (_lastDragTarget is { } target && _dragArgs.EffectVersion != _effectVersion)
        {
            _effectOwner = target;
        }

        _effectVersion = _dragArgs.EffectVersion;
    }

    // The platform hears the accepted effect after enter and over, but only while the control that chose it can still
    // receive the drag; a drop ends the session's entered controls without leaves.
    private void RunDragDefaults()
    {
        if (_stockDrop)
        {
            _phase = RoutePhase.Done;
            CompleteStockTextDrop();
            return;
        }

        NoteEffect();
        if (_drag.Kind is DragInputKind.Enter or DragInputKind.Over)
        {
            var effect = _dragArgs.Effect;
            if (effect != DragEffects.None && (_effectOwner is not { } owner || !CanReceiveDrag(owner)))
            {
                effect = DragEffects.None;
            }

            var stock = _stockCandidate;
            TextMoveSource? move = null;
            LocalTextRotation? rotation = null;
            LocalTextTransfer? transfer = null;
            DragEffects stockEffect = _effectOwner is null && !_dragArgs.Handled && stock is not null
                ? StockTextEffect(stock, out move, out rotation, out transfer) : DragEffects.None;
            bool useStock = stockEffect != DragEffects.None;
            if (useStock) { effect = stockEffect; }
            ShowStockPreview(useStock ? stock : null);
            if (_surface.Host is { } host)
            {
                _acceptedDrop = effect == DragEffects.None
                    ? default : new(_drag.Session, useStock ? stock : _effectOwner, effect, useStock, _drag.Position,
                        move, rotation, transfer);
                host.Native?.AcceptDrag(_drag.Session, effect, rotation);
                if (effect != DragEffects.None)
                {
                    host.EndDesignerDragRefusal(_drag.Session);
                }
            }
        }
        else if (_drag.Kind == DragInputKind.Drop && _drag.Arrival is not { Refused: true })
        {
            _entered.Clear();
        }

        _phase = RoutePhase.Done;
    }

    // The end of a drag route, completed or failed: a failed enter or over refuses the drop, every drop is completed
    // exactly once, and the entered controls stand for what was really delivered.
    private void EndDragRoute(RoutePhase phase, bool failed, bool retiringInputMode)
    {
        if (retiringInputMode && phase == RoutePhase.DragLeave)
        {
            // A started leave owns its delivery. Unstarted leaves are still owed to controls that saw Enter.
            for (var index = _leaving.Count - 1; index >= _step; index--)
            {
                _entered.Add(_leaving[index]);
            }
        }

        var drag = _drag;
        var host = _routeHost;
        if (ShouldResumeDragLeaves(drag.Kind, host, retiringInputMode))
        {
            host?.Input.ResumeDragLeaves(drag.Kind == DragInputKind.Leave ? drag : drag.AsRefusedLeave());
        }
        else if (_stockDrop || drag.Kind == DragInputKind.Leave ||
            (drag.Kind == DragInputKind.Drop && drag.Arrival is not { Refused: true }))
        {
            // The session is over: owed leaves were delivered or failed with the route.
            _entered.Clear();
            _dragSession = default;
            _acceptedDrop = default;
            _revokedStockPosition = null;
        }

        if (_stockDrop || failed && _stockPreview is not null)
        {
            _acceptedDrop = default;
            ShowStockPreview(null);
        }
        // A retired handler keeps its old argument object. Release the router's current payload and targets.
        PruneEntered();
        _drag = default;
        _stockDrop = false;
        _stockCandidate = null;
        _dragRoute.Clear();
        _leaving.Clear();
        _lastDragTarget = null;
        _effectOwner = null;
        _dragArgs.ReleaseData();

        if (drag.Kind == DragInputKind.Drop)
        {
            host?.SettleDrop();
        }
        else if (failed && !retiringInputMode && drag.Kind is DragInputKind.Enter or DragInputKind.Over
            && phase is RoutePhase.DragLeave or RoutePhase.DragEnter or RoutePhase.DragRoute or RoutePhase.DragDefaults)
        {
            _surface.Host?.Native?.AcceptDrag(drag.Session, DragEffects.None);
        }
    }

    private bool ShouldResumeDragLeaves(DragInputKind kind, WindowHost? host, bool retiringInputMode) =>
        _entered.Count > 0 && (_stockDrop || retiringInputMode &&
            (kind == DragInputKind.Leave || (kind == DragInputKind.Drop && host is { DropWasDelivered: false })));

    // Forgets drag state tied to the surface or to a detached subtree.
    private void ForgetDrag(Control? root)
    {
        if (root is null)
        {
            // Native retirement settles the showing's pending drop. A suspended handler keeps its own arguments.
            _entered.Clear();
            _dragRoute.Clear();
            _leaving.Clear();
            ShowStockPreview(null);
            StopDragScroll();
            _stockDrop = false;
            _stockCandidate = null;

            // A drag this surface started ends with it; its late completion no longer speaks for this window.
            _dragId++;
            _dragging = false;
            _dragSession = default;
            _acceptedDrop = default;
            _revokedStockPosition = null;
            _drag = default;
            _lastDragTarget = null;
            _effectOwner = null;
            _dragArgs = new DragEventArgs(_surface.Root);
            return;
        }

        // A detached control is owed no leave, and its entered membership ends at the detach itself, so attached again it is
        // a new target that gets a new enter. Steps hold no index across deliveries, so this is safe in any phase.
        for (var index = _entered.Count - 1; index >= 0; index--)
        {
            if (IsInside(_entered[index], root))
            {
                _entered.RemoveAt(index);
            }
        }
    }
}
