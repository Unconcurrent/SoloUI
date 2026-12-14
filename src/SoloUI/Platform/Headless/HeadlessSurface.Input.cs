using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Platform.Headless;

/// <content>Input injection and drag sessions, delivered at the next <see cref="HeadlessPlatform.Wait"/>.</content>
internal abstract partial class HeadlessSurface
{
    private readonly Dictionary<DragSessionId, DragSession> _sessions = [];
    private readonly List<DragSessionId> _completedDrops = [];
    private TaskCompletionSource<Result<DragEffects, PlatformException>>? _outgoingDrag;
    private PointerButtons _buttons;
    private long _nextDragSession;

    /// <summary>Gets or sets the modifier keys reported with injected input.</summary>
    public KeyModifiers Modifiers { get; set; }

    /// <summary>Gets or sets the system's negotiated drag action that the next drag enter and over events carry.</summary>
    public DragEffects SuggestedDragEffect { get; set; }

    /// <summary>Gets the drops the framework finished with <see cref="CompleteDrop"/>, in order.</summary>
    public IReadOnlyList<DragSessionId> CompletedDrops => _completedDrops;

    /// <summary>Gets whether a drag started from this surface is running.</summary>
    public bool IsDragging => _outgoingDrag is not null;

    /// <summary>Gets the data of the drag started from this surface, while it runs.</summary>
    public DragData? OutgoingDragData { get; private set; }

    public bool SupportsLocalTextMove => true;
    public bool SupportsLocalDesignerDrag => Platform.RoutesLocalDesignerDrag;
    public bool SupportsRenderedDesignerDrag => Platform.RoutesLocalDesignerDrag;
    internal DragEffects OutgoingDragEffects { get; private set; }

    /// <summary>Injects a pointer entering the surface at <paramref name="position"/>.</summary>
    public InputOrigin EnterPointer(PointF position) =>
        QueuePointer(PointerInputKind.Enter, position, PointerButton.None, OriginKind.Other);

    /// <summary>Injects a pointer leaving the surface.</summary>
    public InputOrigin LeavePointer(PointF position) =>
        QueuePointer(PointerInputKind.Leave, position, PointerButton.None, OriginKind.Other);

    /// <summary>Injects a pointer move to <paramref name="position"/>.</summary>
    public InputOrigin MovePointer(PointF position, PointerDeviceKind deviceKind = PointerDeviceKind.Unknown) =>
        QueuePointer(PointerInputKind.Move, position, PointerButton.None, OriginKind.Other, deviceKind);

    internal void InjectTouch(TouchInputKind kind, long id, PointF position, long device = 0, float magnification = 0)
    {
        ThrowIfDisposed();
        var origin = kind == TouchInputKind.Down ? Platform.IssueOrigin(this, OriginKind.TouchPress) : InputOrigin.None;
        var touch = new TouchInput(kind, new(device, id), position, Platform.Clock.GetTimestamp(), origin, magnification);
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Touch, this) { Touch = touch });
    }

    /// <summary>Injects a press of <paramref name="button"/> at <paramref name="position"/>.</summary>
    public InputOrigin PressPointer(PointerButton button, PointF position)
    {
        _buttons |= ButtonFlag(button);
        return QueuePointer(PointerInputKind.Down, position, button, OriginKind.PointerPress);
    }

    /// <summary>Injects a release of <paramref name="button"/> at <paramref name="position"/>.</summary>
    public InputOrigin ReleasePointer(PointerButton button, PointF position)
    {
        ClearButton(button);
        var origin = Platform.ContextMenuOnRelease && button == PointerButton.Right
            ? OriginKind.ContextMenuRelease : OriginKind.Other;
        return QueuePointer(PointerInputKind.Up, position, button, origin);
    }

    internal void ClearButton(PointerButton button)
    {
        _buttons &= ~ButtonFlag(button);
        Platform.Release(this, button, Key.None);
    }

    /// <summary>Injects the system ending pointer capture.</summary>
    public void LoseCapture()
    {
        ThrowIfDisposed();
        ReadOnlySpan<PointerButton> buttons =
            [PointerButton.Left, PointerButton.Middle, PointerButton.Right, PointerButton.Back, PointerButton.Forward];
        foreach (var button in buttons)
        {
            Platform.Release(this, button, Key.None);
        }

        _buttons = PointerButtons.None;
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.PointerCaptureLost, this));
    }

    /// <summary>Injects a scroll at <paramref name="position"/>.</summary>
    public InputOrigin Scroll(
        PointF position, float deltaX, float deltaY, WheelUnit unit, PointerDeviceKind deviceKind = PointerDeviceKind.Unknown)
    {
        ThrowIfDisposed();
        var origin = Platform.IssueOrigin(this, OriginKind.Other);
        var wheel = new WheelInput(position, deltaX, deltaY, unit, Modifiers, Platform.Clock.GetTimestamp(), origin, deviceKind);
        InjectWheel(wheel);
        return origin;
    }

    internal void InjectWheel(in WheelInput wheel)
    {
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Wheel, this) { Wheel = wheel });
    }

    /// <summary>Injects a key press, or a repeat of a held key.</summary>
    public InputOrigin PressKey(Key key, bool repeat = false) => QueueKey(isDown: true, key, repeat);

    /// <summary>Injects a key release.</summary>
    public InputOrigin ReleaseKey(Key key)
    {
        Platform.Release(this, PointerButton.None, key);
        return QueueKey(isDown: false, key, repeat: false);
    }

    /// <summary>Injects typed text, delivered only while text input is enabled, as a backend drops it otherwise.</summary>
    public void TypeText(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        ChangeText(new TextInputChange(0, 0, 0, 0, _textInput.Revision), text, string.Empty);
    }

    /// <summary>Injects an input-method change, delivered only while text input is enabled.</summary>
    public void ChangeText(in TextInputChange change, string committed, string composition)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(committed);
        ArgumentNullException.ThrowIfNull(composition);
        if (!_textInput.Enabled)
        {
            return;
        }

        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.TextInput, this)
        {
            TextChange = change,
            Committed = committed,
            Composition = composition,
        });
    }

    /// <summary>Starts an injected drag from another program over this surface and returns its session.</summary>
    public DragSessionId EnterDrag(DragData data, DragEffects allowed, PointF position)
    {
        ThrowIfDisposed();
        var session = new DragSessionId(++_nextDragSession);
        var local = data.TextMove is { } move && Platform.FindLocalTextDrag(data) is { } source
            ? new IncomingTextDrag(source, data, move, new(move)) : null;
        _sessions[session] = new DragSession(DragSessionState.Active, DragEffects.None, local);
        QueueDrag(session, DragInputKind.Enter, data, allowed, position, DragEffects.None);
        return session;
    }

    /// <summary>Injects a drag move, or the drag leaving the surface, which ends the session.</summary>
    /// <exception cref="InvalidOperationException">The session is not active.</exception>
    public void MoveDrag(DragSessionId session, DragData data, DragEffects allowed, PointF position, bool leave = false)
    {
        var state = ActiveSession(session);
        if (leave)
        {
            _sessions[session] = state with { State = DragSessionState.Ended };
        }

        QueueDrag(session, leave ? DragInputKind.Leave : DragInputKind.Over, data, allowed, position, DragEffects.None);
        if (leave) { _sessions[session] = _sessions[session] with { LocalText = null }; }
    }

    /// <summary>Injects a drop; the dropped effect is the one the framework last accepted for the session.</summary>
    /// <exception cref="InvalidOperationException">The session is not active.</exception>
    public void Drop(DragSessionId session, DragData data, DragEffects allowed, PointF position, SynchronousDrop? arrival = null)
    {
        var state = ActiveSession(session);
        _sessions[session] = state with { State = DragSessionState.Dropped };
        QueueDrag(session, DragInputKind.Drop, data, allowed, position, state.Accepted, arrival);
    }

    /// <summary>Gets the effect last accepted for <paramref name="session"/>, or None if the transfer was refused.</summary>
    public DragEffects AcceptedEffect(DragSessionId session) =>
        _sessions.TryGetValue(session, out var state) ? state.Accepted : DragEffects.None;

    /// <inheritdoc/>
    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (IsDisposed || _outgoingDrag is not null || !Platform.IsCurrentOrigin(origin, this, OriginUse.HeldPointerPress))
        {
            // Edge case: a stale or foreign origin, or a drag already running, starts nothing.
            return new(new PlatformException("The drag needs a live press and an idle source surface."));
        }

        if (data.Toolbox is { } toolbox &&
            (!SupportsLocalDesignerDrag || allowedEffects != DragEffects.Copy || !toolbox.TryIssue(this, origin)))
        {
            return new(new PlatformException("The Toolbox copy needs a current local placement request."));
        }

        _outgoingDrag = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OutgoingDragData = data;
        OutgoingDragEffects = allowedEffects;
        data.TextMove?.Activate();
        return new(new ValueTask<Result<DragEffects, PlatformException>>(_outgoingDrag.Task));
    }

    /// <summary>Ends the drag started from this surface with <paramref name="effect"/>, as the target's answer.</summary>
    public void EndDrag(DragEffects effect) => EndDrag(new Result<DragEffects, PlatformException>(effect));

    internal void EndDrag(Result<DragEffects, PlatformException> result)
        => FinishOutgoingDrag(result, transfer: null);

    private void FinishOutgoingDrag(Result<DragEffects, PlatformException> result, LocalTextTransfer? transfer)
    {
        var drag = _outgoingDrag;
        _outgoingDrag = null;
        var offer = OutgoingDragData;
        OutgoingDragData = null;
        OutgoingDragEffects = DragEffects.None;
        _pairedTextDrop = default;
        try { transfer?.Confirm(); }
        finally
        {
            offer?.TextMove?.Retire();
            drag?.SetResult(result);
        }
    }

    /// <inheritdoc/>
    public void AcceptDrag(DragSessionId session, DragEffects effect)
    {
        // Only an active session takes answers; late answers for a dropped, left or unknown session change nothing.
        if (_sessions.TryGetValue(session, out var state) && state.State == DragSessionState.Active)
        {
            _sessions[session] = state with { Accepted = effect };
        }
    }

    /// <inheritdoc/>
    public void CompleteDrop(DragSessionId session, bool accept)
    {
        // Only a dropped session completes, once; anything else is ignored, as a backend ignores stale sessions.
        if (_sessions.TryGetValue(session, out var state) && state.State == DragSessionState.Dropped)
        {
            if (accept && state.Accepted == DragEffects.Move && state.LocalText is { Transfer.HasInsertion: true } pair)
            {
                pair.Source.RecordPairedTextDrop(this, session, pair);
            }
            _sessions[session] = new(DragSessionState.Ended, accept ? state.Accepted : DragEffects.None);
            _completedDrops.Add(session);
        }
    }

    internal bool TakeFinishedDrag(DragSessionId session, out DragEffects effect)
    {
        effect = DragEffects.None;
        if (!_sessions.TryGetValue(session, out var state) || state.State != DragSessionState.Ended) { return false; }
        _sessions.Remove(session);
        _completedDrops.Remove(session);
        effect = state.Accepted;
        return true;
    }

    private DragSession ActiveSession(DragSessionId session) =>
        _sessions.TryGetValue(session, out var state) && state.State == DragSessionState.Active
            ? state
            : throw new InvalidOperationException("The drag session is not active; it was never entered, has left or was dropped.");

    private static PointerButtons ButtonFlag(PointerButton button) => button switch
    {
        PointerButton.None => PointerButtons.None,
        PointerButton.Left => PointerButtons.Left,
        PointerButton.Middle => PointerButtons.Middle,
        PointerButton.Right => PointerButtons.Right,
        PointerButton.Back => PointerButtons.Back,
        PointerButton.Forward => PointerButtons.Forward,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unknown pointer button."),
    };

    /// <summary>Retires every incoming drag session, so late answers for them change nothing.</summary>
    private void EndIncomingDragSessions()
    {
        foreach (var session in _sessions.Keys.ToArray())
        {
            if (_sessions[session].State != DragSessionState.Ended)
            {
                _sessions[session] = new DragSession(DragSessionState.Ended, DragEffects.None);
            }
        }
    }

    internal InputOrigin QueuePointer(PointerInputKind kind, PointF position, PointerButton button, OriginKind originKind,
        PointerDeviceKind deviceKind = PointerDeviceKind.Unknown, InputOrigin continuingPress = default)
    {
        ThrowIfDisposed();
        var origin = Platform.IssueOrigin(this, originKind, button);
        var pointer = new PointerInput(kind, position, button, _buttons, Modifiers, Platform.Clock.GetTimestamp(),
            origin, deviceKind, continuingPress);
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Pointer, this) { Pointer = pointer });
        return origin;
    }

    private InputOrigin QueueKey(bool isDown, Key key, bool repeat)
    {
        ThrowIfDisposed();
        var origin = Platform.IssueOrigin(this, isDown && !repeat ? OriginKind.KeyPress : OriginKind.Other, key: key);
        var input = new KeyInput(isDown, key, key, Modifiers, repeat, Platform.Clock.GetTimestamp(), origin);
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Key, this) { Key = input });
        return origin;
    }

    private void QueueDrag(
        DragSessionId session, DragInputKind kind, DragData data, DragEffects allowed, PointF position, DragEffects dropped,
        SynchronousDrop? arrival = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(data);
        var suggested = kind is DragInputKind.Enter or DragInputKind.Over ? SuggestedDragEffect : DragEffects.None;
        var pair = _sessions[session].LocalText;
        var local = pair is not null && ReferenceEquals(pair.Offer, data) && ReferenceEquals(pair.Source.OutgoingDragData, data)
            ? pair : null;
        var drag = new DragInput(session, kind, position, data, allowed, Modifiers, dropped, suggested, Arrival: arrival,
            LocalTextMove: local?.Move)
        {
            TextTransfer = local?.Transfer,
        };
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.Drag, this) { Drag = drag });
    }

    private enum DragSessionState
    {
        Active,
        Dropped,
        Ended,
    }

    private readonly record struct DragSession(DragSessionState State, DragEffects Accepted, IncomingTextDrag? LocalText = null);
}
