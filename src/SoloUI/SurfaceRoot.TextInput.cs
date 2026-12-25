using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class SurfaceRoot
{
    private TextInputPart? _textInput;
    private char[] _surrounding = [];
    private int _inputRevision;
    private int _inputLifetime;
    private TextInputRequest _publishedRequest;
    private long _publishedSourceRevision;
    private RectangleF _publishedCaret;

    private TextInputPart? DesiredTextInput => HoldsKeyboard && Owner.ActiveDesignSurface is null
        && KeyboardRecipient?.CompositionIfAny?.TextInput is { AcceptsTextInput: true } input ? input : null;

    internal void UpdateTextInputRecipient() => UpdateTextInputRecipientCapturing().ThrowIfAny();

    internal CleanupFailures UpdateTextInputRecipientCapturing()
    {
        if (DesiredTextInput == _textInput)
        {
            return default;
        }

        var failures = ReleaseTextInputCapturing(_textInput);
        if (_textInput is null && DesiredTextInput is { } current)
        {
            _textInput = current;
            _inputLifetime = unchecked(_inputLifetime + 1);
            var revision = _inputRevision;
            var publication = default(CleanupFailures);
            publication.Capture(current, static part => part.StartContext());
            publication.Capture((this, current), static state => state.Item1.PublishTextInput(state.current));
            failures.Add(publication);
            if (publication.HasFailures && (_inputRevision == revision || _inputRevision == unchecked(revision + 1)))
            {
                failures.Add(ReleaseTextInputCapturing(current));
            }
        }

        return failures;
    }

    internal void ReleaseTextInput(TextInputPart? part) => ReleaseTextInputCapturing(part).ThrowIfAny();

    private CleanupFailures ReleaseTextInputCapturing(TextInputPart? part)
    {
        if (part is null || _textInput != part)
        {
            return default;
        }

        _textInput = null;
        Host?.RetireTextDelivery();
        _publishedRequest = default;
        var disabled = new TextInputState(false, default, TextInputPurpose.Normal, string.Empty, 0, 0, ++_inputRevision);
        var failures = default(CleanupFailures);
        failures.Capture((Native: Host?.Native, State: disabled), static state => state.Native?.SetTextInput(state.State));
        failures.Capture(part, static current => current.EndContext());
        return failures;
    }

    internal void RefreshTextInput(TextInputPart part, bool restart, TextInputDeliverySequence? cause = null)
    {
        if (part != _textInput)
        {
            return;
        }

        if (restart)
        {
            var failures = ReleaseTextInputCapturing(part);
            failures.Add(UpdateTextInputRecipientCapturing());
            failures.ThrowIfAny();
        }
        else
        {
            PublishTextInput(part, cause: cause);
        }
    }

    internal void RelocateTextInput(TextInputPart part)
    {
        if (part == _textInput) { PublishTextInput(part, locationOnly: true); }
    }

    private void PublishTextInput(TextInputPart part, bool locationOnly = false, TextInputDeliverySequence? cause = null)
    {
        if (part.Owner is not { } owner || Host is not { Native: { } native } host)
        {
            return;
        }

        var revision = _inputRevision;
        var request = part.ReadRequest();
        if (part != _textInput || part != DesiredTextInput || owner.Surface != this ||
            Host?.Native != native || revision != _inputRevision)
        {
            return;
        }

        var origin = owner.WindowOrigin;
        var caret = request.CaretBounds;
        caret.Offset(origin.X, origin.Y);
        var content = request with { CaretBounds = default };
        long sourceRevision = request.BorrowedSource?.Revision ?? 0;
        if (locationOnly && (caret == _publishedCaret || content != _publishedRequest || sourceRevision != _publishedSourceRevision))
        {
            return;
        }
        var surrounding = request.IsPassword ? string.Empty : request.SurroundingText;
        ArgumentNullException.ThrowIfNull(surrounding);
        bool borrowed = !request.IsPassword && request.BorrowedSource is not null;
        int length = CheckedSurroundingLength(request, borrowed ? request.BorrowedLength : surrounding.Length);

        int version = locationOnly ? _inputRevision : AdvanceTextInputRevision(cause);
        TextInputState state = request.IsPassword
            ? new(true, host.ToSystem(caret), TextInputPurpose.Password, string.Empty, 0, 0, version)
            : new(true, host.ToSystem(caret), TextInputPurpose.Normal, surrounding, request.Caret, request.SelectionAnchor, version,
                request.BorrowedStart, request.DocumentSelection);
        if (borrowed && request.BorrowedSource is { } source)
        {
            using var read = source.Read();
            var slice = source is Text.TextDocument document
                ? document.Range(request.BorrowedStart, length, ref _surrounding)
                : read.Span.Slice(request.BorrowedStart, length);
            native.SetTextInput(state, slice);
        }
        else { native.SetTextInput(state); }
        _publishedRequest = content;
        _publishedSourceRevision = sourceRevision;
        _publishedCaret = caret;
    }

    private int AdvanceTextInputRevision(TextInputDeliverySequence? cause)
    {
        int before = _inputRevision++;
        Host?.PublishTextDelivery(before, _inputRevision, cause);
        return _inputRevision;
    }

    private static int CheckedSurroundingLength(in TextInputRequest request, int length)
    {
        if ((uint)length > 4000 || !request.IsPassword &&
            ((uint)request.Caret > (uint)length || (uint)request.SelectionAnchor > (uint)length))
        {
            throw new InvalidOperationException("Invalid surrounding text for the input method.");
        }
        return length;
    }

    internal bool ReceivesTextInputRevision(int revision) => revision == _inputRevision && HasTextInputRecipient();

    internal bool ReceivesTextInputLifetime(int lifetime) => lifetime == _inputLifetime && HasTextInputRecipient();

    internal int TextInputLifetime => _inputLifetime;

    internal bool ReceivesTextInputPart(TextInputPart part) => _textInput == part && HasTextInputRecipient();

    internal bool TryGetTextInputBounds(int revision, TextInputRange requested, ReadOnlySpan<char> marked,
        out TextInputRange covered, out RectangleF bounds)
    {
        covered = default;
        bounds = default;
        if (revision != _inputRevision || !HasTextInputRecipient() || _textInput?.Owner is not { } owner ||
            !_textInput.TryGetInputBounds(requested, marked, out covered, out bounds)) { return false; }
        var origin = owner.WindowOrigin;
        bounds.Offset(origin.X, origin.Y);
        return true;
    }

    internal bool TryGetTextInputIndex(int revision, PointF point, ReadOnlySpan<char> marked, out int index)
    {
        index = default;
        if (revision != _inputRevision || !HasTextInputRecipient() || _textInput?.Owner is not { } owner) { return false; }
        var origin = owner.WindowOrigin;
        return _textInput.TryGetInputIndex(new(point.X - origin.X, point.Y - origin.Y), marked, out index);
    }

    private bool HasTextInputRecipient() =>
        _textInput is { } input && input == DesiredTextInput && input.Owner == KeyboardRecipient;

    internal void DeliverKeyboardText(ReadOnlySpan<char> text)
    {
        if (_textInput is { } part && part == DesiredTextInput)
        {
            part.Apply(new TextInputEdit(0, 0, 0, 0, text, [], keyboardFallback: true));
        }
    }

    internal void DeliverTextInput(in WindowInput input, WindowInputQueue queue)
    {
        var change = input.TextChange;
        var delivery = input.TextDelivery;
        if (_textInput is not { } part || (delivery?.Revision ?? change.Revision) != _inputRevision ||
            (change.Replacement.HasValue && change.Revision != _inputRevision) ||
            part != DesiredTextInput || part.Owner != KeyboardRecipient)
        {
            return;
        }

        var edit = new TextInputEdit(change.DeleteBefore, change.DeleteAfter, change.CompositionCursorStart,
            change.CompositionCursorEnd, queue.Committed(input), queue.Composition(input), change.Replacement, change.KeyboardFallback);
        if (delivery is null) { part.Apply(edit); }
        else if (Host is { } host && delivery.Begin(host))
        {
            bool accepted = false;
            try { accepted = part.ApplySequenced(edit, delivery); }
            finally { delivery.Finish(accepted); }
        }
    }
}
