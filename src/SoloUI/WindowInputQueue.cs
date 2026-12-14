using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>What a queued window event is.</summary>
internal enum WindowInputKind
{
    CloseRequested,
    ActivationChanged,
    Pointer,
    Touch,
    PointerCaptureLost,
    PointerPressRetired,
    HeldTextDrag,
    Wheel,
    Key,
    KeyboardKey,
    KeyboardText,
    TextInput,
    TextDeliveryEnd,
    Drag,
    ToolboxDrag,
    HoverRefresh,
    Placed,
    Dismissed,
    NativeAction,
}

/// <summary>One window event waiting for its turn: input and the window events section 7 orders with input.</summary>
internal struct WindowInput
{
    public WindowInputKind Kind;
    public PointerInput Pointer;
    public TouchInput Touch;
    public (InputOrigin Origin, Input.PointerButton Button, bool HasHeldButtons) RetiredPress;
    public int HeldTextGesture;
    public WheelInput Wheel;
    public KeyInput Key;
    public ReceiverKeyboardContext? KeyboardContext;
    public int KeyboardRevision;
    public int? KeyboardTextLifetime;
    public TextInputChange TextChange;
    public TextInputDeliverySequence? TextDelivery;
    public DragInput Drag;
    public bool Active;
    public IPlatformSurface? ActivationRecipient;
    public System.Drawing.RectangleF Placed;
    public int PlacementRevision;
    public PlatformException? PopupRefusal;
    public int TextStart;
    public int CommittedLength;
    public int CompositionLength;
    public int PointsStart;
    public int PointsCount;

    internal readonly bool IsReceiverKeyboard =>
        KeyboardContext is not null || Kind is WindowInputKind.KeyboardKey or WindowInputKind.KeyboardText;

    internal readonly WindowHost KeyboardTarget(WindowHost receiver) => KeyboardContext?.Resolve() ?? receiver;
}

/// <summary>
/// A window's events in arrival order. A routed event and its handlers complete before the next is taken, so events
/// arriving while a route is suspended wait here.
/// </summary>
/// <remarks>
/// Consecutive moves with the same buttons and device kind combine, keeping at most <see cref="MaxIntermediatePoints"/>
/// earlier positions, oldest dropped first. Text arriving as spans is copied into one reused buffer. Once grown,
/// queuing allocates nothing.
/// </remarks>
internal sealed class WindowInputQueue
{
    /// <summary>The most intermediate positions one combined move keeps.</summary>
    public const int MaxIntermediatePoints = 256;

    private readonly Queue<WindowInput> _queue = new(32);
    private char[] _text = new char[64];
    private PointF[] _points = new PointF[16];
    private int _textLength;
    private int _pointsLength;
    private int _activationCount;
    private WindowInput _lastMove;
    private bool _lastIsMove;

    /// <summary>Gets the number of waiting events.</summary>
    public int Count => _queue.Count + (_lastIsMove ? 1 : 0);
    internal bool HasActivation => _activationCount > 0;

    internal void EnqueueActivation(in WindowInput input)
    {
        Enqueue(input);
        _activationCount++;
    }

    internal bool TryDequeueActivation(out WindowInput input)
    {
        input = default;
        if (!HasActivation) { return false; }
        if (_queue.TryPeek(out var first) && first.Kind == WindowInputKind.ActivationChanged)
        {
            return TryDequeue(out input);
        }

        // Applying modal lifecycle state must leave parked input in its original order.
        bool found = false;
        for (int remaining = _queue.Count; remaining > 0; remaining--)
        {
            var queued = _queue.Dequeue();
            if (!found && queued.Kind == WindowInputKind.ActivationChanged)
            {
                input = queued;
                _activationCount--;
                found = true;
            }
            else
            {
                _queue.Enqueue(queued);
            }
        }
        return found;
    }

    /// <summary>Queues a non-pointer-move event.</summary>
    public void Enqueue(in WindowInput input)
    {
        FlushMove();
        _queue.Enqueue(input);
    }

    // On designer entry, retire waiting drag requests without disturbing the order or borrowed buffers of other input.
    internal void RefuseDragRequests(Func<DragInput, DragInput?> refuse)
    {
        for (var remaining = _queue.Count; remaining > 0; remaining--)
        {
            var input = _queue.Dequeue();
            var context = input.KeyboardContext is { IsSnapshot: true } ? input.KeyboardContext : null;
            if (input.Kind == WindowInputKind.Drag && input.Drag.Kind != DragInputKind.Leave)
            {
                if (refuse(input.Drag) is not { } leave)
                {
                    continue;
                }

                input.Drag = leave;
            }

            _queue.Enqueue(input);
        }
    }

    // A mode change can interrupt drag cleanup itself. Resume the owed leaves ahead of later arrivals.
    internal void ResumeDragLeaves(in DragInput leave)
    {
        var waiting = _queue.Count;
        _queue.Enqueue(new WindowInput { Kind = WindowInputKind.Drag, Drag = leave });
        for (var index = 0; index < waiting; index++)
        {
            _queue.Enqueue(_queue.Dequeue());
        }
    }

    /// <summary>Queues a pointer event, combining consecutive moves.</summary>
    public void EnqueuePointer(in PointerInput pointer)
    {
        if (pointer.Kind != PointerInputKind.Move)
        {
            Enqueue(new WindowInput { Kind = WindowInputKind.Pointer, Pointer = pointer });
            return;
        }

        if (_lastIsMove && _lastMove.Pointer.Buttons == pointer.Buttons && _lastMove.Pointer.DeviceKind == pointer.DeviceKind)
        {
            // Edge case: a burst of moves while a route is suspended becomes one move with its path kept, bounded.
            if (_lastMove.PointsCount == MaxIntermediatePoints)
            {
                Array.Copy(_points, _lastMove.PointsStart + 1, _points, _lastMove.PointsStart, MaxIntermediatePoints - 1);
                _points[_lastMove.PointsStart + MaxIntermediatePoints - 1] = _lastMove.Pointer.Position;
            }
            else
            {
                AppendPoint(_lastMove.Pointer.Position);
                _lastMove.PointsCount++;
            }

            _lastMove.Pointer = pointer;
            return;
        }

        FlushMove();
        _lastMove = new WindowInput { Kind = WindowInputKind.Pointer, Pointer = pointer, PointsStart = _pointsLength };
        _lastIsMove = true;
    }

    /// <summary>Queues a text-input change, copying its spans.</summary>
    public void EnqueueText(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition,
        ReceiverKeyboardContext? keyboardContext = null, TextInputDeliverySequence? delivery = null) =>
        EnqueueText(WindowInputKind.TextInput, change, committed, composition, keyboardContext, delivery: delivery);

    internal void EnqueueKeyboardText(ReadOnlySpan<char> text, ReceiverKeyboardContext? keyboardContext, int? lifetime = null) =>
        EnqueueText(WindowInputKind.KeyboardText, default, text, [], keyboardContext, lifetime);

    private void EnqueueText(WindowInputKind kind, in TextInputChange change, ReadOnlySpan<char> committed,
        ReadOnlySpan<char> composition, ReceiverKeyboardContext? keyboardContext, int? lifetime = null,
        TextInputDeliverySequence? delivery = null)
    {
        var start = _textLength;
        AppendText(committed);
        AppendText(composition);
        Enqueue(new WindowInput
        {
            Kind = kind,
            TextChange = change,
            TextDelivery = delivery,
            KeyboardContext = keyboardContext,
            KeyboardTextLifetime = lifetime,
            TextStart = start,
            CommittedLength = committed.Length,
            CompositionLength = composition.Length,
        });
    }

    internal bool HasKeyboardContextAtHead => _queue.TryPeek(out var first) && first.KeyboardContext is not null;

    private bool StartsWithKeyboardFor(WindowHost popup) =>
        _queue.TryPeek(out var first) && first.KeyboardContext?.Resolve() == popup;

    // A parked owner hands off the initial run for this exact showing. The popup now owns those events.
    internal void TransferKeyboardPrefixTo(WindowHost popup)
    {
        if (!StartsWithKeyboardFor(popup))
        {
            return;
        }

        var target = popup.Input;
        target.FlushMove();
        var laterEvents = target._queue.Count;
        do
        {
            var input = _queue.Dequeue();
            var context = input.KeyboardContext is { IsSnapshot: true } ? input.KeyboardContext : null;
            if (input.Kind is WindowInputKind.KeyboardText or WindowInputKind.TextInput)
            {
                target.EnqueueText(input.Kind, input.TextChange, Committed(input), Composition(input), context,
                    input.KeyboardTextLifetime, input.TextDelivery);
            }
            else
            {
                input.KeyboardContext = context;
                target.Enqueue(input);
            }
        }
        while (StartsWithKeyboardFor(popup));

        for (var index = 0; index < laterEvents; index++)
        {
            target._queue.Enqueue(target._queue.Dequeue());
        }
    }

    /// <summary>Takes the oldest event.</summary>
    /// <returns><see langword="false"/> when none waits.</returns>
    public bool TryDequeue(out WindowInput input)
    {
        if (_queue.Count == 0)
        {
            FlushMove();
        }

        if (!_queue.TryDequeue(out input))
        {
            // Every event is consumed, so the text and point buffers start over.
            _textLength = 0;
            _pointsLength = 0;
            return false;
        }

        if (input.Kind == WindowInputKind.ActivationChanged) { _activationCount--; }
        return true;
    }

    /// <summary>Gets the committed text of a dequeued text event, valid until the queue empties.</summary>
    public ReadOnlySpan<char> Committed(in WindowInput input) => _text.AsSpan(input.TextStart, input.CommittedLength);

    /// <summary>Gets the composition text of a dequeued text event, valid until the queue empties.</summary>
    public ReadOnlySpan<char> Composition(in WindowInput input) =>
        _text.AsSpan(input.TextStart + input.CommittedLength, input.CompositionLength);

    /// <summary>Gets the intermediate positions of a combined move, oldest first, valid until the queue empties.</summary>
    public ReadOnlySpan<PointF> IntermediatePoints(in WindowInput input) => _points.AsSpan(input.PointsStart, input.PointsCount);

    private void FlushMove()
    {
        if (_lastIsMove)
        {
            _lastIsMove = false;
            _queue.Enqueue(_lastMove);
        }
    }

    private void AppendText(ReadOnlySpan<char> text)
    {
        if (_textLength + text.Length > _text.Length)
        {
            Array.Resize(ref _text, Math.Max(_text.Length * 2, _textLength + text.Length));
        }

        text.CopyTo(_text.AsSpan(_textLength));
        _textLength += text.Length;
    }

    private void AppendPoint(PointF point)
    {
        if (_pointsLength == _points.Length)
        {
            Array.Resize(ref _points, _points.Length * 2);
        }

        _points[_pointsLength++] = point;
    }
}
