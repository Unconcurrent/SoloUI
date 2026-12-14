namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private (Popup Popup, int Attachment)? _selectedWindowPopup;

    private bool SelectWindowPopupStructure(object selected)
    {
        _selectedWindowPopup = null;
        if (selected is not Popup popup ||
            FindOwner(popup) is not { Owner: Window owner, With: object[] order } position ||
            !ReferenceEquals(owner, _original) || position.Member != _windowPopups)
        {
            return false;
        }

        _selectedWindowPopup = (popup, popup.Attachment);
        _ownedChildActions.Visible = true;
        _ownedChildEarlier.Name = "MoveWindowPopupEarlier";
        _ownedChildLater.Name = "MoveWindowPopupLater";
        int index = Array.FindIndex(order, item => ReferenceEquals(item, popup));
        bool current = IsLiveWindowPopup(popup) && WindowPopupOrderMatches(order);
        _ownedChildEarlier.Enabled = current && index > 0;
        _ownedChildLater.Enabled = current && index >= 0 && index + 1 < order.Length;
        return true;
    }

    private bool IsOriginalPopupOwner() => IsActive && !_showing.IsRetiring && ReferenceEquals(_original.Host, _showing);

    private bool IsLiveWindowPopup(Popup popup) =>
        !popup.IsDisposingOrDisposed && popup.Parent is null && ReferenceEquals(popup.OwnerWindow, _original) &&
        ReferenceEquals(popup.Window, _original) && _original.Popups.Contains(popup);

    private bool IsCurrentWindowPopupSelection(Popup popup) =>
        _selectedWindowPopup is { } selected && ReferenceEquals(selected.Popup, popup) &&
        selected.Attachment == popup.Attachment && ReferenceEquals(_selected, popup) && IsLiveWindowPopup(popup);

    private bool WindowPopupOrderMatches(object[] expected) => IsOriginalPopupOwner() &&
        DeclaredChildren(_original, _windowPopups).SequenceEqual(expected, ReferenceEqualityComparer.Instance) &&
        _original.Popups.Where(_document.IsIncluded).SequenceEqual(expected, ReferenceEqualityComparer.Instance);

    private WindowPopupChange CaptureWindowPopupChange(bool trackSelection)
    {
        object[] order = DeclaredChildren(_original, _windowPopups);
        if (!WindowPopupOrderMatches(order)) { throw new OwnedChildStructureChangedException(); }
        return new(_document.Relationship(_original, _windowPopups), _original.Popups.StructureRevision,
            trackSelection ? _ownedContentSelectionRevision : null);
    }

    private void VerifyWindowPopupChange(WindowPopupChange change, int mutations = 0)
    {
        if (!IsOriginalPopupOwner() || _original.Popups.StructureRevision != unchecked(change.Revision + mutations) ||
            !ReferenceEquals(_document.Relationship(_original, _windowPopups), change.Recorded) ||
            change.SelectionRevision is int selection && selection != _ownedContentSelectionRevision)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private WindowPopupMembership CaptureWindowPopupMembership(Popup popup)
    {
        if (!_history.WindowPopups.TryGetValue(popup, out var membership) || membership.Attachment != popup.Attachment)
        {
            membership = new(popup);
            _history.WindowPopups.AddOrUpdate(popup, membership);
        }
        return membership;
    }

    private bool IsCurrentWindowPopupMembership(WindowPopupMembership membership) =>
        IsLiveWindowPopup(membership.Popup) && membership.Attachment == membership.Popup.Attachment &&
        _history.WindowPopups.TryGetValue(membership.Popup, out var current) && ReferenceEquals(current, membership);

    private ValueTask MoveSelectedWindowPopup(Popup popup, int direction)
    {
        if (!IsCurrentWindowPopupSelection(popup) || !IsOriginalPopupOwner())
        {
            _status.Text = "Select the popup again before editing.";
            return default;
        }
        object[] before = DeclaredChildren(_original, _windowPopups);
        int from = Array.FindIndex(before, child => ReferenceEquals(child, popup));
        int to = from + direction;
        if (from < 0 || (uint)to >= (uint)before.Length || before[to] is not Popup neighbor) { return default; }

        var first = CaptureWindowPopupMembership(popup);
        var second = CaptureWindowPopupMembership(neighbor);
        var after = (object[])before.Clone();
        (after[from], after[to]) = (after[to], after[from]);
        try
        {
            PublishWindowPopupMove(first, second, before, after);
            RecordEdit(session => session.PublishWindowPopupMove(first, second, after, before),
                session => session.PublishWindowPopupMove(first, second, before, after));
        }
        catch (InvalidOperationException failure) { ReportWindowPopupRefusal(failure); }
        return default;
    }

    private void PublishWindowPopupMove(WindowPopupMembership first, WindowPopupMembership second, object[] before, object[] after)
    {
        if (!WindowPopupOrderMatches(before) || !IsCurrentWindowPopupMembership(first) || !IsCurrentWindowPopupMembership(second))
        {
            throw new StaleHistoryException("The authored popup order or attachment changed.");
        }
        var change = CaptureWindowPopupChange(trackSelection: false);
        if (!_original.Popups.SwapAttached(first.Popup, second.Popup)) { throw new OwnedChildStructureChangedException(); }
        VerifyWindowPopupChange(change, mutations: 1);
        if (!_original.Popups.Where(_document.IsIncluded).SequenceEqual(after, ReferenceEqualityComparer.Instance))
        {
            throw new OwnedChildStructureChangedException();
        }
        _document.RecordContent(_original, _windowPopups, after);
        RevealWindowPopup(first.Popup);
    }

    private ValueTask DeleteWindowPopup(OwnedPosition position, Popup popup)
    {
        try
        {
            if (!IsCurrentWindowPopupSelection(popup)) { throw new OwnedChildStructureChangedException(); }
            var removed = OwnedSubtree(popup).ToArray();
            var change = CaptureWindowPopupChange(trackSelection: true);
            var edit = MakeWindowPopupEdit(position, removed);
            RemoveAuthoredWindowPopup(edit, change);
            WriteWindowPopupEdit(edit, inserted: false);
            RecordEdit(session => session.ReplayWindowPopup(edit, insert: true), session => session.ReplayWindowPopup(edit, insert: false));
        }
        catch (InvalidOperationException failure) { ReportWindowPopupRefusal(failure); }
        return default;
    }

    private void RemoveWindowPopup(Popup popup, object[] subtree, WindowPopupChange change)
    {
        VerifyWindowPopupChange(change);
        if (HasExternalReference(subtree))
        {
            throw new InvalidOperationException("Clear references to this popup and its children before deleting it.");
        }
        int attachment = popup.Attachment;
        try { _original.Popups.Remove(popup); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { throw new OwnedChildStructureChangedException(failure); }
        VerifyWindowPopupChange(change, mutations: 1);
        if (popup.OwnerWindow is not null || popup.Window is not null || popup.IsDisposingOrDisposed ||
            popup.Attachment != unchecked(attachment + 1))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private OwnedPosition InsertWindowPopup(Popup popup, WindowPopupChange change, int? index = null)
    {
        VerifyWindowPopupChange(change);
        if (popup is { IsDisposingOrDisposed: true } || popup.OwnerWindow is not null ||
            popup.Parent is not null || popup.Window is not null)
        {
            throw new InvalidOperationException("The popup is already owned or unavailable.");
        }
        int attachment = popup.Attachment;
        try { _original.Popups.Insert(index ?? _original.Popups.Count, popup); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { throw new OwnedChildStructureChangedException(failure); }
        VerifyWindowPopupInsertion(change, popup, attachment);
        return ReadInsertedPosition(_original, _windowPopups, popup, (IDesignItems)_windowPopups, null, null, null) ??
            throw new OwnedChildStructureChangedException();
    }

    private void VerifyWindowPopupInsertion(WindowPopupChange change, Popup popup, int attachment)
    {
        VerifyWindowPopupChange(change, mutations: 1);
        if (!IsLiveWindowPopup(popup) || popup.Attachment != unchecked(attachment + 1))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private WindowPopupEdit MakeWindowPopupEdit(OwnedPosition position, object[] subtree) =>
        new(CaptureWindowPopupMembership((Popup)position.Child), (object[])position.Without!, (object[])position.With!, subtree);

    private void CommitWindowPopupInsertion(OwnedPosition position, object[] subtree)
    {
        var edit = MakeWindowPopupEdit(position, subtree);
        WriteWindowPopupEdit(edit, inserted: true);
        RecordEdit(session => session.ReplayWindowPopup(edit, insert: false), session => session.ReplayWindowPopup(edit, insert: true));
    }

    private void ReplayWindowPopup(WindowPopupEdit edit, bool insert)
    {
        var popup = edit.Membership.Popup;
        if (!WindowPopupOrderMatches(insert ? edit.Without : edit.With) ||
            edit.Subtree.OfType<Control>().Any(control => control.IsDisposingOrDisposed) ||
            !insert && !IsCurrentWindowPopupMembership(edit.Membership))
        {
            throw new StaleHistoryException("The authored popup or its owner changed.");
        }

        var change = CaptureWindowPopupChange(trackSelection: false);
        if (insert) { RestoreWindowPopup(edit, change); }
        else { RemoveAuthoredWindowPopup(edit, change); }
        WriteWindowPopupEdit(edit, insert);
    }

    private void RestoreWindowPopup(WindowPopupEdit edit, WindowPopupChange change)
    {
        var popup = edit.Membership.Popup;
        var relations = ReadAvailableWindowPopupSubtree(edit);

        int attachment = popup.Attachment;
        _ = InsertWindowPopup(popup, change, WindowPopupReinsertionIndex(edit));
        bool matches = WindowPopupSubtreeMatches(relations);
        VerifyWindowPopupInsertion(change, popup, attachment);
        if (matches) { return; }

        // A callback can move a child during adoption. Release only our still-closed adoption so Undo can retry.
        if (!popup.IsOpen)
        {
            RemoveWindowPopup(popup, edit.Subtree, change with { Revision = _original.Popups.StructureRevision });
        }
        throw WindowPopupSubtreeUnavailable();
    }

    private void RemoveAuthoredWindowPopup(WindowPopupEdit edit, WindowPopupChange change)
    {
        var popup = edit.Membership.Popup;
        var relations = ReadAvailableWindowPopupSubtree(edit);
        int index = _original.Popups.IndexOfIdentity(popup);
        RemoveWindowPopup(popup, edit.Subtree, change);
        bool matches = WindowPopupSubtreeMatches(relations);
        VerifyWindowPopupChange(change, mutations: 1);
        if (matches) { return; }

        // A removal callback can move a descendant. Reattach only the popup so this edit can retry after repair.
        _ = InsertWindowPopup(popup, change with { Revision = unchecked(change.Revision + 1) }, index);
        RememberWindowPopupMembership(edit.Membership);
        if (_selectedWindowPopup is { Popup: var selected } && ReferenceEquals(selected, popup))
        {
            _selectedWindowPopup = (popup, popup.Attachment);
        }
        throw WindowPopupSubtreeUnavailable();
    }

    private DesignContentRelation[] ReadAvailableWindowPopupSubtree(WindowPopupEdit edit)
    {
        var subtree = new HashSet<object>(edit.Subtree, ReferenceEqualityComparer.Instance);
        var relations = _document.Content.Where(relation => subtree.Contains(relation.Instance) &&
            relation.Member is IDesignContent { Kind: DesignContentKind.Slot or DesignContentKind.Collection }).ToArray();
        if (!WindowPopupSubtreeMatches(relations)) { throw WindowPopupSubtreeUnavailable(); }
        return relations;
    }

    private bool WindowPopupSubtreeMatches(DesignContentRelation[] relations)
    {
        foreach (var relation in relations)
        {
            if (!ReferenceEquals(_document.Relationship(relation.Instance, relation.Member), relation)) { return false; }
            if (relation.Member is IDesignItems items)
            {
                var expected = relation.Value as IEnumerable<object> ?? [];
                var live = Enumerable.Range(0, items.Count(relation.Instance))
                    .Select(index => items.ReadAt(relation.Instance, index))
                    .Where(child => child is not null && _document.Find(child) is not null);
                if (!live.SequenceEqual(expected, ReferenceEqualityComparer.Instance)) { return false; }
            }
            else if (relation.Member is IDesignContent slot && !ReferenceEquals(slot.Read(relation.Instance), relation.Value))
            {
                return false;
            }
        }
        return true;
    }

    private static InvalidOperationException WindowPopupSubtreeUnavailable() =>
        new("The popup's authored children must be available before changing its ownership.");

    private int WindowPopupReinsertionIndex(WindowPopupEdit edit)
    {
        int ordinal = Array.FindIndex(edit.With, child => ReferenceEquals(child, edit.Membership.Popup));
        if (ordinal + 1 < edit.With.Length) { return _original.Popups.IndexOfIdentity((Popup)edit.With[ordinal + 1]); }
        return ordinal > 0 ? _original.Popups.IndexOfIdentity((Popup)edit.With[ordinal - 1]) + 1 : _original.Popups.Count;
    }

    private void WriteWindowPopupEdit(WindowPopupEdit edit, bool inserted)
    {
        _document.RecordContent(_original, _windowPopups, inserted ? edit.With : edit.Without);
        _document.Include(edit.Subtree, include: inserted);
        if (inserted) { RememberWindowPopupMembership(edit.Membership); }
        RevealWindowPopup(inserted ? edit.Membership.Popup : _original);
    }

    private void RememberWindowPopupMembership(WindowPopupMembership membership)
    {
        membership.Attachment = membership.Popup.Attachment;
        _history.WindowPopups.AddOrUpdate(membership.Popup, membership);
    }

    private void RevealWindowPopup(Control selection)
    {
        _status.Text = string.Empty;
        RefreshTree();
        Select(selection);
        _ = _tree.Focus();
    }

    private void ReportWindowPopupRefusal(Exception failure)
    {
        if (!IsActive) { return; }
        RefreshTree();
        _status.Text = failure.Message;
    }

    private readonly record struct WindowPopupChange(DesignContentRelation? Recorded, int Revision, int? SelectionRevision);
    private sealed record WindowPopupEdit(WindowPopupMembership Membership, object[] Without, object[] With, object[] Subtree);

    private sealed class WindowPopupMembership(Popup popup)
    {
        internal Popup Popup { get; } = popup;
        internal int Attachment { get; set; } = popup.Attachment;
    }
}
