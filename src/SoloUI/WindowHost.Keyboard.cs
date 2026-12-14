using System.Drawing;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class WindowHost
{
    private ReceiverKeyboardContext? _receiverKeyboard;
    private ReceiverKeyboardContext? _snapshotKeyboard;
    private TextInputDeliverySequence? _textDelivery;

    /// <inheritdoc/>
    public void Key(in KeyInput input) => Key(input, []);

    /// <inheritdoc/>
    public void Key(in KeyInput input, ReadOnlySpan<char> text)
    {
        if (input.IsDown) { Root.Router.InterruptWheelContinuation(); }
        if (DiscardsInput) { return; }

        Input.Enqueue(new WindowInput { Kind = WindowInputKind.Key, Key = input });
        if (!text.IsEmpty)
        {
            int lifetime = Root.TextInputLifetime;
            if (Root.ReceivesTextInputLifetime(lifetime))
            {
                Input.EnqueueKeyboardText(text, keyboardContext: null, lifetime);
            }
        }
    }

    public void KeyboardKey(in KeyInput input)
    {
        if (input.IsDown) { Root.Router.InterruptWheelContinuation(); }
        if (!DiscardsInput)
        {
            var queue = ReceiverKeyboardQueue(out var context);
            queue.Enqueue(new WindowInput { Kind = WindowInputKind.KeyboardKey, Key = input, KeyboardContext = context });
        }
    }

    public void KeyboardText(ReadOnlySpan<char> text)
    {
        if (!DiscardsInput)
        {
            var queue = ReceiverKeyboardQueue(out var context);
            queue.EnqueueKeyboardText(text, context);
        }
    }

    internal WindowHost? KeyboardPopup => Window?.Popups.KeyboardSurface?.Host;

    private WindowInputQueue ReceiverKeyboardQueue(out ReceiverKeyboardContext? context)
    {
        var popup = KeyboardPopup;
        if (IsRouteSuspended && popup is not null)
        {
            context = null;
            return popup.Input;
        }

        context = ReceiverContextFor(popup ?? this);
        return Input;
    }

    private ReceiverKeyboardContext ReceiverContextFor(WindowHost target) =>
        _receiverKeyboard?.Showing == target ? _receiverKeyboard : _receiverKeyboard = new(target);

    internal ReceiverKeyboardContext? CurrentReceiverContext =>
        _receiverKeyboard is { } context && context.Showing == (KeyboardPopup ?? this) ? context : null;

    internal void RetireKeyboardShowing(WindowHost showing)
    {
        if (_receiverKeyboard?.Showing == showing)
        {
            _receiverKeyboard = null;
        }
    }

    // Only an owner turn can advance the receiver's ordered stream. Popup input cannot reassign its pending events.
    internal void FinishReceiverTurn(ReceiverKeyboardContext? before)
    {
        if (before is null)
        {
            return;
        }

        var after = KeyboardPopup ?? this;
        if (before.Showing != after)
        {
            before.AdvanceTo(ReceiverContextFor(after));
        }
    }

    private WindowInputQueue? SnapshotKeyboardQueue(out ReceiverKeyboardContext? context)
    {
        context = null;
        if (DiscardsInput || Root.Owner.Host is not { } owner) { return null; }
        context = _snapshotKeyboard ??= new(this, isSnapshot: true);
        return owner.IsRouteSuspended ? Input : owner.Input;
    }

    public void KeyboardInputSnapshot(in KeyInput input, int revision, ReadOnlySpan<char> text,
        TextInputDeliverySequence? sequence = null)
    {
        if (sequence is not null && (!ReferenceEquals(_textDelivery, sequence) || !sequence.CanDeliver(this))) { return; }
        if (SnapshotKeyboardQueue(out var context) is not { } queue) { return; }
        EnqueueSnapshotKey(queue, input, context, revision, null, sequence);
        if (!text.IsEmpty)
        {
            queue.EnqueueText(new TextInputChange(0, 0, 0, 0, revision) { KeyboardFallback = true }, text, [], context, sequence);
        }
    }

    public void KeyboardFallbackSnapshot(in KeyInput input, int revision, ReadOnlySpan<char> text)
    {
        if (!Root.ReceivesTextInputRevision(revision) || SnapshotKeyboardQueue(out var context) is not { } queue) { return; }
        int lifetime = Root.TextInputLifetime;
        EnqueueSnapshotKey(queue, input, context, revision, lifetime);
        if (!text.IsEmpty) { queue.EnqueueKeyboardText(text, context, lifetime); }
    }

    private static void EnqueueSnapshotKey(WindowInputQueue queue, in KeyInput input,
        ReceiverKeyboardContext? context, int revision, int? lifetime, TextInputDeliverySequence? sequence = null)
    {
        queue.Enqueue(new WindowInput
        {
            Kind = WindowInputKind.KeyboardKey,
            Key = input,
            KeyboardContext = context,
            KeyboardRevision = revision,
            KeyboardTextLifetime = lifetime,
            TextDelivery = sequence,
        });
    }

    public TextInputDeliverySequence? OpenTextDelivery(int revision)
    {
        if (DiscardsInput || !Root.ReceivesTextInputRevision(revision)) { return null; }
        RetireTextDelivery();
        return _textDelivery = new(this, revision, Root.TextInputLifetime);
    }

    internal void RetireTextDelivery()
    {
        _textDelivery?.Retire();
        _textDelivery = null;
    }

    internal void PublishTextDelivery(int before, int after, TextInputDeliverySequence? cause) =>
        _textDelivery?.Published(before, after, cause);

    public void EndTextDelivery(TextInputDeliverySequence sequence)
    {
        if (!ReferenceEquals(_textDelivery, sequence) || SnapshotKeyboardQueue(out var context) is not { } queue)
        {
            sequence.Retire();
            return;
        }
        queue.Enqueue(new WindowInput
        {
            Kind = WindowInputKind.TextDeliveryEnd,
            KeyboardContext = context,
            TextDelivery = sequence,
        });
    }

    public void KeyboardCompositionSequence(TextInputDeliverySequence sequence, in TextInputChange change,
        ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
        if (ReferenceEquals(_textDelivery, sequence) && sequence.CanDeliver(this))
        {
            SnapshotKeyboardQueue(out var context)?.EnqueueText(change, committed, composition, context, sequence);
        }
    }

    public void KeyboardComposition(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
        SnapshotKeyboardQueue(out var context)?.EnqueueText(change, committed, composition, context);
    }

    public bool TryGetTextInputBounds(int revision, TextInputRange requested, ReadOnlySpan<char> marked,
        out TextInputRange covered, out RectangleF bounds) => Root.TryGetTextInputBounds(revision, requested, marked,
            out covered, out bounds);

    public bool TryGetTextInputIndex(int revision, PointF point, ReadOnlySpan<char> marked, out int index) =>
        Root.TryGetTextInputIndex(revision, point, marked, out index);

    /// <inheritdoc/>
    public void TextInput(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> composition)
    {
        if (!DiscardsInput)
        {
            Input.EnqueueText(change, committed, composition);
        }
    }
}
