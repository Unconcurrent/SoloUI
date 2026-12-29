using System.Drawing;
using SoloUI.Input;
using TextPart = SoloUI.Visuals.Text;

namespace SoloUI.Text;

/// <summary>Edits the document shown by an adopted Text visual through the surface's selection and input routes.</summary>
public sealed partial class Edit : InputBehavior, IEditTarget
{
    private readonly TextPart _text;
    private readonly ControlPart[] _dependencies;
    private readonly NativeInput _native;
    private readonly EditProjection _projection = new();
    private IDisposable? _changes;
    private long _group = 1;
    private bool _readOnly;
    private bool _password;

    /// <summary>Creates editing and native input parts for a Text visual backed by a TextDocument.</summary>
    /// <remarks>Adopt the visual first, this behavior next and <see cref="TextInput"/> last.</remarks>
    public Edit(TextPart text, bool multiline = false) : base(InputBehaviorPhase.Text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Document = text.Source as TextDocument ?? throw new ArgumentException("Editing requires a text document.", nameof(text));
        _text = text;
        _dependencies = [text];
        _native = new(this);
        Multiline = multiline;
    }

    /// <summary>Gets the document that owns committed text and history.</summary>
    public TextDocument Document { get; }

    /// <summary>Gets whether this editor accepts line breaks.</summary>
    public bool Multiline { get; }

    /// <summary>Gets the native input part to adopt in the same control.</summary>
    public TextInputPart TextInput => _native;

    internal Action? CaretChanged { get; set; }
    internal Action<bool>? InputContextChanged { get; set; }
    internal Action? CompositionStarted { get; set; }
    internal Action? CompositionCancelled { get; set; }
    internal bool HasPreedit => !_native.Preedit.IsEmpty;
    internal TextPart Presentation => _text;
    internal TextCommit? CommitText { get; set; }
    internal TextCommit? ReadOnlyCommitText { get; set; }
    internal TextComplete? CompleteInsertion { get; set; }

    internal delegate bool TextCommit(ReadOnlySpan<char> text, TextInputDeliverySequence? delivery);
    internal delegate InsertionCompletion? TextComplete(int start, int end, ReadOnlySpan<char> text);
    internal readonly record struct InsertionCompletion(string Suffix, object Selection, Action Committed);

    internal int CaretOffset => Owner is { Surface: { } surface } ?
        surface.TextSelection.GetMemberRange(_text.SelectionMember)?.Active.Offset ?? _text.SelectionMember.LastCaret : 0;

    internal (int Anchor, int Caret)? Selection => TryTarget(out var target)
        ? (RangeOf(target).Anchor, RangeOf(target).Active) : null;

    internal bool SelectRange(int start, int length)
    {
        if (!TryTarget(out var target)) { return false; }
        BreakGroup();
        target.Surface.TextSelection.Set(new(target.Member, start, TextAffinity.Backward),
            new(target.Member, start + length, TextAffinity.Forward));
        return true;
    }

    internal bool SelectTouch(PointF point, bool word, TextPosition? fixedEnd, out TextPosition start, out TextPosition end)
    {
        start = end = default;
        if (!TryTarget(out var target) || !_text.TryHit(point, out var hit, clamp: true)) { return false; }
        var caret = new TextPosition(target.Member, hit.Index, hit.Affinity);
        if (fixedEnd is { } anchor)
        {
            start = anchor;
            end = caret;
        }
        else if (word)
        {
            var (offset, length) = target.Member.WordAt(hit.Index, hit.Affinity);
            start = new(target.Member, offset, TextAffinity.Backward);
            end = new(target.Member, offset + length, TextAffinity.Forward);
        }
        else { start = end = caret; }
        BreakGroup();
        target.Surface.TextSelection.Set(start, end);
        return true;
    }

    internal bool ReplaceRange(int start, int length, ReadOnlySpan<char> text, bool grouped,
        TextInputDeliverySequence? delivery = null, int? caretInInsertion = null)
        => TryTarget(out var target)
            && Replace(target, new(start, start + length, TextAffinity.Forward), text, grouped, delivery,
                caretInInsertion) == Replacement.ContentChanged;

    internal bool HasSelection(int start, int end) =>
        TryTarget(out var target) && RangeOf(target) is { } range && range.Start == start && range.Length == end - start;

    internal bool OwnsSelection(object selection) =>
        TryTarget(out var target) && ReferenceEquals(target.Surface.TextSelection.EditorSelection, selection);

    internal long EditGroup => _group;

    internal void EndEditGroup() => BreakGroup();

    internal void RelocateNativeCaret() => Owner?.Surface?.RelocateTextInput(_native);

    internal System.Drawing.RectangleF CaretBounds
    {
        get
        {
            if (Owner is not { Surface: { } surface } owner || surface.FocusedControl != owner) { return default; }
            Target target = new(owner, surface, _text.SelectionMember);
            Range range = RangeOf(target);
            return _text.InputCaretBounds(range.Active, range.Affinity);
        }
    }

    /// <summary>Gets or sets whether UI editing is disabled while selection and copy remain available.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            VerifyAccess();
            if (_readOnly == value) { return; }
            _readOnly = value;
            BreakGroup();
            Owner?.Surface?.Router.RevalidateDragAcceptance();
            if (ReadOnlyCommitText is not null)
            {
                _native.Synchronize(restart: true);
            }
            else
            {
                Owner?.Surface?.UpdateTextInputRecipient();
            }
            if (Owner is Controls.TextField ownerField) { ownerField.NotifyDesignFieldChanged(nameof(Controls.TextField.ReadOnly)); }
        }
    }

    /// <summary>Gets or sets whether the view masks text and excludes it from copy and native surrounding text.</summary>
    public bool Password
    {
        get => _password;
        set
        {
            VerifyAccess();
            if (_password == value) { return; }
            _password = value;
            if (Owner is { } owner)
            {
                _text.SelectionMember.IsCopyable = !value;
                RefreshProjection();
                owner.Invalidate(Affects.Measure | Affects.Paint);
                owner.InvalidateSelectionOrder();
                owner.Surface?.Router.RevalidateDragAcceptance();
            }
            _native.Synchronize(restart: true);
        }
    }

    /// <inheritdoc/>
    public bool CanCopy => !_password && TryTarget(out var target) && target.Surface.TextSelection.HasCopyableSelection(target.Owner);

    /// <inheritdoc/>
    public bool CanCut => !_readOnly && !_password && TryTarget(out var target) && HasSelectedText(target);

    /// <inheritdoc/>
    public bool CanPaste => !_readOnly && TryTarget(out _);

    /// <inheritdoc/>
    public bool CanUndo => CanPaste && Document.CanReplay(redo: false);

    /// <inheritdoc/>
    public bool CanRedo => CanPaste && Document.CanReplay(redo: true);

    /// <inheritdoc/>
    protected override IReadOnlyList<ControlPart> Dependencies => _dependencies;

    internal override void Adopted()
    {
        TextSelectionMember member = _text.SelectionMember;
        member.IsCopyable = !_password;
        member.PlacesCaretOnPress = true;
        member.EditorCaretMoved = RefreshCaret;
        _text.Projection = _projection;
        RefreshProjection();
        _changes = Document.Subscribe(ApplyDocumentChange, null);
    }

    internal override void Released()
    {
        _changes?.Dispose();
        _changes = null;
        if (_text.Owner == Owner)
        {
            TextSelectionMember member = _text.SelectionMember;
            member.IsCopyable = true;
            member.PlacesCaretOnPress = false;
            member.EditorCaretMoved = null;
            _text.Projection = null;
        }
    }

    /// <inheritdoc/>
    public bool SelectAll()
    {
        if (!TryTarget(out var target)) { return false; }
        BreakGroup();
        return target.Surface.TextSelection.SelectAll(target.Member);
    }

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> CopyAsync() => !_password && TryTarget(out var target)
        ? target.Surface.TextSelection.CopySelectionAsync(target.Owner) : new(new Result<bool, Exception>(false));

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> CutAsync()
    {
        if (_password || _readOnly || !TryTarget(out var target) || !HasSelectedText(target) ||
            target.Surface.Host is not { } host)
        {
            return new(new Result<bool, Exception>(false));
        }

        var edit = CaptureClipboardEdit(target, host);
        return BindClipboardResult(CommitCutAsync(edit), host);
    }

    private async ValueTask<Result<bool, Exception>> CommitCutAsync(ClipboardEdit edit)
    {
        var copy = await edit.Target.Surface.TextSelection.CopySelectionAsync(edit.Target.Owner);
        if (!copy.IsSuccess || !copy.Value) { return copy; }
        return new(!_password && IsCurrent(edit) && Replace(edit.Target, edit.Range, [], grouped: false) != Replacement.Unchanged);
    }

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> PasteAsync(CancellationToken cancellationToken = default)
    {
        if (_readOnly || !TryTarget(out var target) || target.Surface.Host is not { } host)
        {
            return new(new Result<bool, Exception>(false));
        }
        return BindClipboardResult(CommitPasteAsync(CaptureClipboardEdit(target, host), cancellationToken), host);
    }

    private async ValueTask<Result<bool, Exception>> CommitPasteAsync(ClipboardEdit edit, CancellationToken cancellationToken)
    {
        var incoming = await edit.Showing.Application.Clipboard.GetTextAsync(edit.Showing.Native, cancellationToken);
        if (!incoming.IsSuccess) { return new(incoming.Error); }
        if (cancellationToken.IsCancellationRequested) { return new(new OperationCanceledException(cancellationToken)); }
        return new(!string.IsNullOrEmpty(incoming.Value) && IsCurrent(edit)
            && Replace(edit.Target, edit.Range, incoming.Value, grouped: false) != Replacement.Unchanged);
    }

    private ClipboardEdit CaptureClipboardEdit(Target target, WindowHost host) =>
        new(target, host, RangeOf(target), Document.Revision, target.Owner.Attachment, target.Surface.ContentFocusEpoch);

    private static ValueTask<Result<bool, Exception>> BindClipboardResult(ValueTask<Result<bool, Exception>> operation, WindowHost host) =>
        !host.Application.IsHosted || operation.IsCompleted ? operation : WaitForClipboardEditAsync(operation, host.ShowingLifetime);

    private static async ValueTask<Result<bool, Exception>> WaitForClipboardEditAsync(
        ValueTask<Result<bool, Exception>> operation, CancellationToken showing)
    {
        try { return await operation.AsTask().WaitAsync(showing).ConfigureAwait(false); }
        catch (OperationCanceledException) when (showing.IsCancellationRequested)
        {
            return new(new OperationCanceledException(showing));
        }
    }

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> UndoAsync() => Replay(redo: false);

    /// <inheritdoc/>
    public ValueTask<Result<bool, Exception>> RedoAsync() => Replay(redo: true);

    internal bool InsertDroppedText(string text, Func<int?> admittedOffset, Action committed)
    {
        if (_readOnly || !TryTarget(out var target)) { return false; }
        EnsureRange(target);
        if (admittedOffset() is not { } offset) { return false; }
        _native.EndPreedit();
        return Replace(target, new(offset, offset, TextAffinity.Forward), text, grouped: false,
            committed: committed) == Replacement.ContentChanged;
    }

    internal bool MoveDroppedText(TextMoveSource source, Func<int?> admittedOffset, Action committed,
        LocalTextRotation? localRotation = null)
    {
        if (_readOnly || !TryTarget(out var target)) { return false; }
        EnsureRange(target);
        if (admittedOffset() is not { } offset ||
            !source.TryArrange(Document, offset, out var rotation, out int caret) || !source.Matches(Document))
        {
            return false;
        }
        if (localRotation?.CanCommit() == false) { return false; }
        BreakGroup();
        return Document.RotateFromEditor(rotation, target.Member.Identity, caret, () =>
        {
            if (localRotation is null) { source.Retire(); }
            else { localRotation.Consume(); }
            committed();
        });
    }

    private ValueTask<Result<bool, Exception>> Replay(bool redo)
    {
        if (_readOnly || !TryTarget(out var target)) { return new(new Result<bool, Exception>(false)); }
        BreakGroup();
        EnsureRange(target);
        return new(new Result<bool, Exception>(Document.Replay(redo, target.Member.Identity)));
    }

    private Replacement Replace(Target target, Range range, ReadOnlySpan<char> text, bool grouped,
        TextInputDeliverySequence? delivery = null, int? caretInInsertion = null, Action? committed = null)
    {
        EnsureRange(target, delivery);
        if (delivery?.Retired == true) { return Replacement.Unchanged; }
        if (!grouped) { BreakGroup(); }
        TextEditGroup group = new(target.Member.Identity, grouped ? _group : 0);
        if (!Multiline && HardLineBreak.Contains(text))
        {
            Span<char> line = text.Length <= 256 ? stackalloc char[text.Length] : new char[text.Length];
            if (caretInInsertion is { } caret) { caretInInsertion = HardLineBreak.Normalize(text[..caret], line); }
            int length = HardLineBreak.Normalize(text, line);
            return ApplyReplacement(target, range, line[..length], group, delivery, caretInInsertion, committed);
        }

        return ApplyReplacement(target, range, text, group, delivery, caretInInsertion, committed);
    }

    private Replacement ApplyReplacement(Target target, Range range, ReadOnlySpan<char> text, TextEditGroup group,
        TextInputDeliverySequence? delivery, int? caretInInsertion, Action? committed, int? anchor = null, object? selectionOwner = null)
    {
        int caret = range.Start + (caretInInsertion ?? text.Length);
        if (Document.ReplaceFromEditor(range.Start, range.Length, text, group, delivery, caret, committed, anchor, selectionOwner))
        {
            return Replacement.ContentChanged;
        }

        // The document suppresses an identical edit. The associated caret move still belongs to this input transaction.
        var selection = target.Surface.TextSelection;
        if (anchor.HasValue) { committed?.Invoke(); }
        if (!selection.StageEditSelection(target.Member, caret, anchor, selectionOwner)) { return Replacement.Unchanged; }
        CleanupFailures failures = default;
        failures.Capture((Editor: this, Delivery: delivery), static state =>
            state.Editor.RefreshEditPresentation(restartNative: false, state.Delivery));
        failures.Capture(selection, static current => current.PublishChange());
        failures.ThrowIfAny();
        return Replacement.CaretMoved;
    }

    private void BreakGroup() => _group = _group == long.MaxValue ? 1 : _group + 1;

    private void RefreshCaret(TextInputDeliverySequence? cause)
    {
        BreakGroup();
        bool wasComposing = !_native.Preedit.IsEmpty;
        if (wasComposing) { _native.EndPreedit(); }
        Owner?.Invalidate(Affects.Paint);
        CaretChanged?.Invoke();
        _native.Synchronize(restart: wasComposing, cause);
    }

    private void ApplyDocumentChange(TextChange change)
    {
        if (Owner is null) { return; }
        TextSelectionMember member = _text.SelectionMember;
        bool external = !ReferenceEquals(change.Origin, member.Identity);
        if (external)
        {
            BreakGroup();
            member.RebaseRememberedCaret(change);
            _native.EndPreedit();
        }
        RefreshEditPresentation(restartNative: external, external ? null : change.Delivery);
    }

    private void RefreshEditPresentation(bool restartNative, TextInputDeliverySequence? cause = null)
    {
        RefreshProjection();
        CaretChanged?.Invoke();
        _native.Synchronize(restart: restartNative, cause);
        Owner?.Invalidate(Affects.Paint);
    }

    private void RefreshProjection()
    {
        if (Owner is not { } owner || !_projection.Active && !_password && _native.Preedit.IsEmpty
            && (Multiline || !Document.HasHardBreaks)) { return; }
        TextSelectionMember member = _text.SelectionMember;
        int anchor = member.LastCaret;
        int active = anchor;
        if (owner.Surface?.TextSelection.GetMemberRange(member) is { } positions)
        {
            anchor = positions.Anchor.Offset;
            active = positions.Active.Offset;
        }

        _projection.Update(Document, Math.Min(anchor, active), Math.Abs(anchor - active), _native.Preedit, _native.PreeditCaret,
            _password, singleLine: !Multiline);
        owner.Invalidate(Affects.Measure | Affects.Paint);
    }

    private bool TryTarget(out Target target)
    {
        VerifyAccess();
        target = default;
        if (Owner is not { Surface: { Host: { Native: not null } } surface } owner
            || !owner.CanTakeInput || surface.FocusedControl != owner)
        {
            return false;
        }

        surface.TextSelection.RebuildOrder(surface.Root);
        TextSelectionMember member = _text.SelectionMember;
        if (!surface.TextSelection.Order.Contains(member)) { return false; }
        target = new(owner, surface, member);
        return true;
    }

    private bool IsCurrent(ClipboardEdit edit)
    {
        var target = edit.Target;
        return !_readOnly && target.Surface.Host == edit.Showing && !edit.Showing.IsRetiring && Owner == target.Owner
            && !target.Owner.IsDisposingOrDisposed && target.Owner.Attachment == edit.Attachment
            && target.Owner.Surface == target.Surface && target.Surface.FocusedControl == target.Owner && target.Owner.CanTakeInput
            && target.Surface.ContentFocusEpoch == edit.Focus && target.Surface.TextSelection.Order.Contains(target.Member)
            && Document.Revision == edit.Revision && RangeOf(target) == edit.Range;
    }

    private readonly record struct ClipboardEdit(Target Target, WindowHost Showing, Range Range, long Revision, int Attachment, int Focus);

    private static bool HasSelectedText(Target target) => RangeOf(target).Length != 0;

    private static Range RangeOf(Target target)
    {
        if (target.Surface.TextSelection.GetMemberRange(target.Member) is { } positions)
        {
            return new(positions.Anchor.Offset, positions.Active.Offset, positions.Active.Affinity);
        }
        return new(target.Member.LastCaret, target.Member.LastCaret, TextAffinity.Forward);
    }

    private static void EnsureRange(Target target, TextInputDeliverySequence? cause = null)
    {
        if (target.Surface.TextSelection.GetMemberRange(target.Member) is null)
        {
            var position = new TextPosition(target.Member, target.Member.LastCaret, TextAffinity.Forward);
            target.Surface.TextSelection.Set(position, position, cause);
        }
    }

    private void VerifyAccess()
    {
        if (Owner is { } owner) { owner.VerifyPartOwnerAccess(); }
        else { VerifyAvailable(); }
    }

    private readonly record struct Target(Control Owner, SurfaceRoot Surface, TextSelectionMember Member);

    private enum Replacement : byte { Unchanged, CaretMoved, ContentChanged }

    private readonly record struct Range(int Anchor, int Active, TextAffinity Affinity)
    {
        internal int Start => Math.Min(Anchor, Active);
        internal int Length => Math.Abs(Anchor - Active);
    }
}
