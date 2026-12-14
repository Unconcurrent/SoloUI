namespace SoloUI.Text;

// Kept by the surface owner across showings so a later range cannot reuse an old observed revision.
internal sealed partial class SurfaceTextSelection(Action committedChange)
{
    private readonly List<ObservedMember> _oldOrder = [];
    private Endpoints? _range;
    private long _revision;
    private long _notified;
    private object? _lastChangedSource;
    private long _lastSourceRevision;
    private bool _orderDirty = true;
    private TextSelectionGesture? _gesture;

    internal TextReadingOrder Order { get; } = new();
    internal TextSelectionGesture Gesture => _gesture ??= new(this);
    internal void CancelHeldDrag() => _gesture?.CancelHeldDrag();

    internal TextSelectionRange? Snapshot => Observable(_range) is { } current
        ? new(current.Scope, Observe(current.Anchor), Observe(current.Active), _revision) : null;

    internal bool HasCaret => _range is not null;
    internal TextPosition? AnchorIn(Control scope) => _range is { } range && range.Scope == scope ? range.Anchor : null;
    internal object? EditorSelection { get; private set; }

    internal void InvalidateAppearance()
    {
        if (Observable(_range) is { } selection) { Invalidate(selection); }
    }

    internal void Clear()
    {
        StageClear();
        PublishChange();
    }

    internal void StageClear() => SetRange(null);

    internal void Retire()
    {
        _gesture?.Retire();
        SetRange(null);
        Order.Clear();
        _oldOrder.Clear();
        _lastChangedSource = null;
        _orderDirty = true;
        PublishChange();
    }

    internal void Set(TextPosition anchor, TextPosition active, TextInputDeliverySequence? cause = null)
    {
        if (!Order.Contains(anchor.Member) || anchor.Member.Scope is not { } scope || !Contains(active.Member, scope))
        {
            throw new ArgumentException("Both endpoints must belong to the same text selection scope.", nameof(active));
        }

        SetRange(new(scope, Align(anchor), Align(active)));
        PublishCaretAndRange(active.Member, cause);
    }

    internal bool Extend(TextPosition active)
    {
        if (_range is not { } range || !Contains(active.Member, range.Scope)) { return false; }
        Set(range.Anchor, active);
        return true;
    }

    internal bool SelectAll(TextSelectionMember member)
    {
        if (!Order.Contains(member) || member.Scope is not { } scope) { return false; }
        TextSelectionMember first = member;
        TextSelectionMember last = member;
        for (int index = 0; index < Order.Count; index++)
        {
            TextSelectionMember candidate = Order[index];
            if (!ReferenceEquals(candidate.Scope, scope)) { continue; }
            if (candidate.Index < first.Index) { first = candidate; }
            if (candidate.Index > last.Index) { last = candidate; }
        }

        SetRange(new(scope, new(first, 0, TextAffinity.Forward), new(last, last.Source.Length, TextAffinity.Backward)));
        PublishCaretAndRange(last);
        return true;
    }

    internal bool TryGetSlice(TextSelectionMember member, out int offset, out int length)
    {
        offset = 0;
        length = 0;
        if (Observable(_range) is not { } range || !Contains(member, range.Scope)) { return false; }
        (TextPosition start, TextPosition end) = Sorted(range);
        if (member.Index < start.Member.Index || member.Index > end.Member.Index) { return false; }
        (offset, length) = MemberSlice(member, start, end, member.Source.Length);
        return length > 0;
    }

    internal (TextPosition Anchor, TextPosition Active)? GetMemberRange(TextSelectionMember member)
        => _range is { } range && ReferenceEquals(range.Anchor.Member, member) && ReferenceEquals(range.Active.Member, member)
            ? (range.Anchor, range.Active) : null;

    internal TextPosition? ActivePosition(TextSelectionMember member) =>
        _range is { } range && range.Active.Member == member ? range.Active : null;

    internal string GetSelectedText()
    {
        if (Observable(_range) is not { } range) { return ""; }
        int count = Copy(range, default);
        if (count == 0) { return ""; }
        return string.Create(count, (Selection: this, Range: range), static (destination, state) =>
            state.Selection.Copy(state.Range, destination));
    }

    internal void RebuildOrder(Control root)
    {
        if (!_orderDirty) { return; }
        BeginOrderUpdate();
        AppendOrder(root, root);
        EndOrderUpdate();
        _orderDirty = false;
    }

    internal void InvalidateOrder() => _orderDirty = true;

    private void AppendOrder(Control control, Control? enclosing)
    {
        if (!control.Visible || !control.Enabled) { return; }
        Control? local = control.SelectionBoundary switch
        {
            TextSelectionBoundary.ControlOnly or TextSelectionBoundary.ControlAndChildren => control,
            TextSelectionBoundary.Disabled => null,
            _ => enclosing,
        };
        if (local is not null && control.CompositionIfAny is { } composition)
        {
            foreach (ControlComposition.PartEntry entry in composition.Parts)
            {
                if (entry.Part is Visuals.Text { IsSelectionContent: true } text)
                {
                    Order.Add(text.SelectionMember, local, text.CopySeparator);
                }
            }
        }

        Control? descendants = control.SelectionBoundary == TextSelectionBoundary.ControlOnly ? null : local;
        foreach (Control child in control.Children) { AppendOrder(child, descendants); }
    }

    internal void BeginOrderUpdate()
    {
        _oldOrder.Clear();
        if (Observable(_range) is { } range)
        {
            (TextPosition start, TextPosition end) = Sorted(range);
            for (int index = start.Member.Index; index <= end.Member.Index; index++)
            {
                TextSelectionMember member = Order[index];
                if (ReferenceEquals(member.Scope, range.Scope))
                {
                    _oldOrder.Add(new(member, member.Separator, member.IsCopyable));
                }
            }
        }

        Order.Clear();
    }

    internal void EndOrderUpdate()
    {
        _gesture?.OrderChanged();
        if (_range is { } range)
        {
            if (!Contains(range.Anchor.Member, range.Scope) || !Contains(range.Active.Member, range.Scope))
            {
                RememberCaret(range.Active);
                _range = null;
                EditorSelection = null;
                if (Observable(range) is not null) { _revision++; }
            }
            else if (Observable(range) is not null && HasOrderChanged(range))
            {
                Invalidate(range);
                _revision++;
            }
        }

        if (_revision != _notified)
        {
            foreach (ObservedMember old in _oldOrder)
            {
                if (Order.Contains(old.Member)) { old.Member.Control.Invalidate(Affects.Paint); }
            }
        }
        _oldOrder.Clear();
    }

    // All dependent surfaces apply a content change before any of them publish the current range.
    internal void ApplyChange(TextChange change)
    {
        if (ReferenceEquals(_lastChangedSource, change.Identity) && _lastSourceRevision == change.Revision) { return; }
        _lastChangedSource = change.Identity;
        _lastSourceRevision = change.Revision;
        _gesture?.ApplyChange(change);
        if (_range is not { } range) { return; }
        if (ReferenceEquals(range.Anchor.Member.Identity, change.Origin)
            && ReferenceEquals(range.Active.Member.Identity, change.Origin))
        {
            StageEditSelection(range.Active.Member, change.EditorCaret, change.EditorAnchor, change.EditorSelection);
            return;
        }

        if (change.Rotation is { } rotation)
        {
            ApplyRotation(range, change, rotation);
            return;
        }

        bool changesSelectedText = TouchesSelection(range, change.Source, change.Start, change.Removed, change.Inserted);
        TextPosition anchor = Transform(range.Anchor, change);
        TextPosition active = Transform(range.Active, change);
        SetRange(new(range.Scope, anchor, active), changesSelectedText);
    }

    internal bool StageEditSelection(TextSelectionMember member, int offset, int? anchor, object? selectionOwner)
    {
        if (_range is not { } range || range.Anchor.Member != member || range.Active.Member != member) { return false; }
        var caret = Align(new(member, offset, TextAffinity.Forward));
        var start = anchor is { } point ? Align(new(member, point, TextAffinity.Backward)) : caret;
        var updated = new Endpoints(range.Scope, start, caret);
        SetRange(updated);
        EditorSelection = selectionOwner;
        return updated != range;
    }

    internal void PublishChange()
    {
        if (_notified == _revision) { return; }
        _notified = _revision;
        committedChange();
    }

    private void PublishCaretAndRange(TextSelectionMember member, TextInputDeliverySequence? cause = null)
    {
        if (member.EditorCaretMoved is not { } moved) { PublishChange(); return; }
        CleanupFailures failures = default;
        failures.Capture((Moved: moved, Cause: cause), static notification => notification.Moved(notification.Cause));
        failures.Capture(this, static selection => selection.PublishChange());
        failures.ThrowIfAny();
    }

    private void SetRange(Endpoints? next, bool changesSelectedText = false)
    {
        EditorSelection = null;
        Endpoints? previous = _range;
        if (previous == next && !changesSelectedText) { return; }
        _range = next;
        if (previous is { } former && !ReferenceEquals(former.Active.Member, next?.Active.Member))
        {
            RememberCaret(former.Active);
        }
        if (previous is { } old && next is { } current && ReferenceEquals(old.Scope, current.Scope)
            && old.Anchor == current.Anchor && old.Active != current.Active)
        {
            // Extending a drag only changes the slices between the former and new active endpoints.
            Invalidate(new(current.Scope, old.Active, current.Active));
        }
        else
        {
            if (previous is { } oldRange) { Invalidate(oldRange); }
            if (next is { } newRange) { Invalidate(newRange); }
        }
        if (changesSelectedText || Observable(previous) != Observable(next)) { _revision++; }
    }

    private static void RememberCaret(TextPosition position)
    {
        if (position.Member.PlacesCaretOnPress)
        {
            position.Member.RememberCaret(position.Offset, position.Affinity);
        }
    }

    private int Copy(Endpoints range, Span<char> destination)
    {
        (TextPosition start, TextPosition end) = Sorted(range);
        int count = 0;
        bool write = !destination.IsEmpty;
        bool hasPrevious = false;
        for (int index = start.Member.Index; index <= end.Member.Index; index++)
        {
            TextSelectionMember member = Order[index];
            if (!ReferenceEquals(member.Scope, range.Scope) || !member.IsCopyable) { continue; }
            if (hasPrevious)
            {
                if (write) { member.Separator.AsSpan().CopyTo(destination[count..]); }
                count = checked(count + member.Separator.Length);
            }
            hasPrevious = true;

            using var read = member.Source.Read();
            (int offset, int length) = MemberSlice(member, start, end, read.Length);
            if (write) { read.CopyTo(offset, destination.Slice(count, length)); }
            count = checked(count + length);
        }
        return count;
    }

    private bool TouchesSelection(Endpoints range, TextSource source, int offset, int removed, int inserted)
    {
        if (Observable(range) is null) { return false; }
        (TextPosition start, TextPosition end) = Sorted(range);
        int oldLength = source.Length - inserted + removed;
        for (int index = start.Member.Index; index <= end.Member.Index; index++)
        {
            TextSelectionMember member = Order[index];
            if (!ReferenceEquals(member.Scope, range.Scope) || !ReferenceEquals(member.Source, source)) { continue; }
            (int begin, int length) = MemberSlice(member, start, end, oldLength);
            int finish = begin + length;
            if ((removed != 0 && offset < finish && offset + removed > begin)
                || (inserted != 0 && offset > begin && offset < finish)) { return true; }
        }
        return false;
    }

    private bool HasOrderChanged(Endpoints range)
    {
        (TextPosition start, TextPosition end) = Sorted(range);
        int count = 0;
        for (int index = start.Member.Index; index <= end.Member.Index; index++)
        {
            TextSelectionMember member = Order[index];
            if (!ReferenceEquals(member.Scope, range.Scope)) { continue; }
            if (count == _oldOrder.Count || _oldOrder[count++] != new ObservedMember(member, member.Separator, member.IsCopyable))
            {
                return true;
            }
        }
        return count != _oldOrder.Count;
    }

    private void Invalidate(Endpoints range)
    {
        (TextPosition start, TextPosition end) = Sorted(range);
        for (int index = start.Member.Index; index <= end.Member.Index; index++)
        {
            TextSelectionMember member = Order[index];
            if (ReferenceEquals(member.Scope, range.Scope)) { member.Control.Invalidate(Affects.Paint); }
        }
    }

    private bool Contains(TextSelectionMember member, Control scope)
        => Order.Contains(member) && ReferenceEquals(member.Scope, scope);

    private static Endpoints? Observable(Endpoints? range)
        => range is { } value && (!ReferenceEquals(value.Anchor.Member, value.Active.Member)
            || value.Anchor.Offset != value.Active.Offset) ? range : null;

    private static (TextPosition Start, TextPosition End) Sorted(Endpoints value)
        => value.Active.IsBefore(value.Anchor) ? (value.Active, value.Anchor) : (value.Anchor, value.Active);

    private static (int Offset, int Length) MemberSlice(TextSelectionMember member, TextPosition start, TextPosition end, int length)
    {
        int offset = ReferenceEquals(member, start.Member) ? start.Offset : 0;
        return (offset, (ReferenceEquals(member, end.Member) ? end.Offset : length) - offset);
    }

    internal static TextPosition Transform(TextPosition point, TextChange change)
    {
        if (!ReferenceEquals(point.Member.Source, change.Source)) { return point; }
        if (change.Rotation is { } rotation)
        {
            return Align(point with { Offset = rotation.MapCaret(point.Offset, point.Affinity) });
        }
        int oldEnd = change.Start + change.Removed;
        int offset = point.Offset;
        if (offset > oldEnd) { offset += change.Inserted - change.Removed; }
        else if (offset >= change.Start)
        {
            bool follows = (offset == oldEnd && change.Removed != 0) || point.Affinity == TextAffinity.Forward;
            offset = follows ? change.Start + change.Inserted : change.Start;
        }

        return Align(point with { Offset = offset });
    }

    private static TextPosition Align(TextPosition value)
        => value with { Offset = value.Member.Align(value.Offset, value.Affinity) };

    private static TextSelectionEndpoint Observe(TextPosition point)
        => new(point.Member.Control, point.Member.Identity, point.Offset, point.Affinity);

    private readonly record struct Endpoints(Control Scope, TextPosition Anchor, TextPosition Active);
    private readonly record struct ObservedMember(TextSelectionMember Member, string Separator, bool IsCopyable);
}
