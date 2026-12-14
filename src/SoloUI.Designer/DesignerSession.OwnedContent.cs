using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _groupContentSlot =
        GroupBox.DesignInfo.Members.Single(static member => member.Name == nameof(GroupBox.Content));
    private static readonly DesignMember _scrollContentSlot =
        ScrollView.DesignInfo.Members.Single(static member => member.Name == nameof(ScrollView.Content));
    private readonly Button _replaceOwnedContent = new()
    {
        Name = "ReplaceGroupContent",
        Text = "Replace content",
        Style = ButtonStyle.Ghost,
        Visible = false,
    };
    private OwnedContentBasis? _ownedContentSelection;
    private OwnedContentBasis? _ownedContentClearSelection;

    private static DesignMember? GuardedContentMember(object owner) => owner switch
    {
        GroupBox => _groupContentSlot,
        ScrollView => _scrollContentSlot,
        TabPage => _tabContentSlot,
        TitleBar => _titleBarContentSlot,
        _ => null,
    };

    private static bool IsGuardedContentSlot(DesignMember member) =>
        ReferenceEquals(member, _groupContentSlot) || ReferenceEquals(member, _scrollContentSlot) ||
        IsSplitSlot(member) || ReferenceEquals(member, _tabContentSlot) || ReferenceEquals(member, _titleBarContentSlot);

    private void SelectOwnedContent(object selected)
    {
        _ownedContentSelectionRevision++;
        _ownedContentClearSelection = ReadSelectedSlotChild(selected);
        SelectSplitContent(selected);
        _ownedContentSelection = selected is Control owner && GuardedContentMember(owner) is { } member &&
            IsLiveAuthoringOwner(owner)
            ? ReadOwnedContent(owner, member)
            : _ownedContentClearSelection;
        RefreshOwnedContentCommand();
    }

    private OwnedContentBasis? ReadSelectedSlotChild(object selected)
    {
        if (selected is not Control { Parent.StructuralOwner: { } owner } child ||
            ReadChildSlotMember(owner, child) is not { } member || !HasSlotParent(child, owner, member) || !IsLiveAuthoringOwner(owner))
        {
            return null;
        }
        var basis = ReadOwnedContent(owner, member);
        return ReferenceEquals(basis.Child, child) && ReferenceEquals(basis.Recorded?.Value, child) ? basis : null;
    }

    private void RefreshOwnedContentCommand()
    {
        _replaceOwnedContent.Visible = _splitContentOwner is null && _ownedContentSelection is { Child: not null } selection &&
            ReferenceEquals(selection.Recorded?.Value, selection.Child);
        _replaceOwnedContent.Enabled = ReadOwnedReplacementType() is not null;
        _replaceOwnedContent.Name = _ownedContentSelection switch
        {
            { Pane: not null } => "ReplaceSplitPaneContent",
            { Member: var member } when ReferenceEquals(member, _tabContentSlot) => "ReplaceTabContent",
            { Member: var member } when ReferenceEquals(member, _titleBarContentSlot) => "ReplaceTitleBarContent",
            { Member: var member } when ReferenceEquals(member, _scrollContentSlot) => "ReplaceScrollContent",
            _ => "ReplaceGroupContent",
        };
        _replaceSplitContent.Visible = _splitContentOwner is not null;
        _replaceSplitContent.Enabled = _replaceOwnedContent.Enabled;
    }

    private DesignTable? ReadOwnedReplacementType() =>
        ReadToolboxChoice() is { IsControl: true } entry
            ? entry.Table
            : null;

    private ValueTask ReplaceOwnedContent()
    {
        return _splitContentOwner is null && _ownedContentSelection is { Child: not null } basis && ReadOwnedReplacementType() is { } table
            ? ReplaceOwnedContent(basis, table, _ownedContentSelectionRevision)
            : default;
    }

    private ValueTask ReplaceOwnedContent(OwnedContentBasis basis, DesignTable table, int selectionRevision)
    {
        _ = TryReplaceOwnedContent(basis, table, selectionRevision);
        return default;
    }

    private bool TryReplaceOwnedContent(OwnedContentBasis basis, DesignTable table, int selectionRevision)
    {
        if (selectionRevision != _ownedContentSelectionRevision) { return false; }
        Control? replacement = null;
        int? initialRevision = null;
        try
        {
            VerifyOwnedContentStart(basis);
            object[] removed = basis.Child is { } child ? OwnedSubtree(child).ToArray() : [];
            VerifyOwnedContentRemoval(removed);
            replacement = table.CreateInstance() as Control ?? throw new InvalidOperationException("Choose a control to place.");
            initialRevision = replacement.ParentRevision;
            VerifyNewOwnedContent(replacement);
            if (selectionRevision != _ownedContentSelectionRevision) { throw new OwnedContentChangedException(); }
            var publication = new OwnedReplacementPublication(table, selectionRevision, []);
            var relations = AssignOwnedContent(basis, replacement, removed, publication);
            _document.Add(replacement, table);
            _document.Declarations.AddRange(publication.Declarations);
            foreach (var relation in relations) { _document.RestoreContent(replacement, relation.Member, relation); }
            RecordOwnedContentEdit(basis, removed, replacement, [replacement]);
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (replacement is not null) { DisposeUnadopted(replacement, basis.Member, initialRevision); }
            ReportOwnedContentRefusal(failure);
        }
        return false;
    }

    private static void ReadOwnedReplacementDeclarations(object replacement, DesignTable table, List<DesignDeclaration> declarations)
    {
        for (DesignTable? current = table; current is not null; current = current.BaseTable)
        {
            foreach (var member in current.Members)
            {
                if (member is IDesignValue entry && entry.TryReadDeclared(replacement, out object? value))
                {
                    declarations.Add(new(replacement, member, value));
                }
            }
        }
    }

    private ValueTask ClearOwnedContent(OwnedPosition position, object[] removed)
    {
        try
        {
            if (_ownedContentClearSelection is not { } basis || !ReferenceEquals(basis.Owner, position.Owner) ||
                !ReferenceEquals(basis.Member, position.Member) || !ReferenceEquals(basis.Child, position.Child))
            {
                throw new OwnedContentChangedException();
            }
            int revision = _ownedContentSelectionRevision;
            AssignOwnedContent(basis, null, removed);
            if ((basis.TitleBarRevision.HasValue || basis.TabBody.HasValue) && revision != _ownedContentSelectionRevision)
            {
                throw new OwnedContentChangedException();
            }
            RecordOwnedContentEdit(basis, removed, null, []);
        }
        catch (InvalidOperationException failure) { ReportOwnedContentRefusal(failure); }
        return default;
    }

    private OwnedPosition? TryInsertOwnedContent(Control owner, DesignMember member, Control child, out Exception? failure)
    {
        var basis = ReadOwnedContent(owner, member);
        try
        {
            if (basis.Child is not null) { throw new InvalidOperationException("Choose an empty authored content slot."); }
            VerifyNewOwnedContent(child);
            AssignOwnedContent(basis, child, []);
            failure = null;
            return new(owner, member, null, child, child, -1, OwnedContent: basis);
        }
        catch (InvalidOperationException error)
        {
            failure = error;
            return null;
        }
    }

    private void VerifyNewOwnedContent(Control child)
    {
        if (_document.Find(child) is not null)
        {
            throw new InvalidOperationException("Choose a new control for the content slot.");
        }
    }

    private void DisposeUnadopted(Control control, DesignMember member, int? previousParentRevision)
    {
        if (control is { Parent: null, Window: null, LogicalToolTipOwner: null } &&
            (!IsGuardedContentSlot(member) ||
                previousParentRevision == control.ParentRevision && _document.Find(control) is null))
        {
            control.Dispose();
        }
    }

    private void ReportOwnedContentRefusal(Exception failure)
    {
        if (!IsActive) { return; }
        RefreshTree();
        _status.Text = failure.Message;
    }

    private OwnedContentBasis ReadOwnedContent(Control owner, DesignMember member)
    {
        var child = ReadSlotChild(owner, member);
        var pane = SplitPaneForSlot(owner, member);
        return new(owner, member, owner.Attachment, child, child?.ParentRevision,
            _document.Relationship(owner, member), pane, pane?.PublicChildrenRevision ?? 0,
            ReferenceEquals(member, _titleBarContentSlot) ? owner.PublicChildrenRevision : null, ReadTabBodySite(owner, member));
    }

    private static Control? ReadSlotChild(Control owner, DesignMember member) => (Control?)((IDesignContent)member).Read(owner);

    private static bool HasSlotParent(Control child, Control owner, DesignMember member) => owner switch
    {
        ScrollView => child.Parent is ScrollViewport viewport && ReferenceEquals(viewport.StructuralOwner, owner),
        SplitView => ReferenceEquals(child.Parent, SplitPaneForSlot(owner, member)),
        _ => ReferenceEquals(child.Parent, owner),
    };

    private bool IsOwnedContentOwner(Control owner, int attachment) =>
        IsActive && _original.Host == _showing && !_showing.IsRetiring &&
        owner.Attachment == attachment && IsLiveAuthoringOwner(owner);

    private void VerifyOwnedContentStart(OwnedContentBasis basis)
    {
        if (!IsOwnedContentOwner(basis.Owner, basis.Attachment) ||
            !ReferenceEquals(ReadSlotChild(basis.Owner, basis.Member), basis.Child) ||
            !MatchesSlotChild(basis.Child, basis, basis.ChildParentRevision) ||
            basis.Pane is { } pane && pane.PublicChildrenRevision != basis.PaneRevision ||
            !TabBodySiteMatches(basis, 0) ||
            !ReferenceEquals(_document.Relationship(basis.Owner, basis.Member), basis.Recorded) ||
            !ReferenceEquals(basis.Child, basis.Recorded?.Value) || !TitleBarSlotMatches(basis))
        {
            throw new OwnedContentChangedException();
        }
    }

    private void VerifyOwnedContentRemoval(object[] removed)
    {
        if (removed.Length != 0 && HasExternalReference(removed))
        {
            throw new InvalidOperationException("Clear references to this content before replacing or clearing it.");
        }
    }

    private static void VerifyIncomingContentReferences(IEnumerable<DesignContentRelation> relations, object[] removed)
    {
        foreach (var relation in relations)
        {
            if (relation.Member is IDesignContent { Kind: DesignContentKind.Reference } &&
                relation.Value is { } target && removed.Contains(target, ReferenceEqualityComparer.Instance))
            {
                throw new InvalidOperationException("The replacement references content being removed.");
            }
        }
    }

    private DesignContentRelation[] AssignOwnedContent(OwnedContentBasis basis, Control? child, object[] removed,
        OwnedReplacementPublication? publication = null)
    {
        if (child is not null && publication is not null)
        {
            _ = StageOwnedReplacement(child, publication, removed);
        }
        VerifyOwnedContentStart(basis);
        VerifyOwnedContentRemoval(removed);
        if (child is { IsDisposingOrDisposed: true } || child is not null && !IsDetachedSlotChild(child))
        {
            throw new InvalidOperationException("The replacement is already owned by another container.");
        }

        int? nextParentRevision = child is null ? null : unchecked(child.ParentRevision + 1);
        try
        {
            ((IDesignContent)basis.Member).Assign(basis.Owner, child);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new OwnedContentChangedException(failure);
        }
        var relations = child is not null && publication is not null ? StageOwnedReplacement(child, publication, removed) : [];
        VerifyOwnedContentResult(basis, child, nextParentRevision);
        VerifyOwnedContentRemoval(removed);
        return relations;
    }

    private DesignContentRelation[] StageOwnedReplacement(Control child, OwnedReplacementPublication publication, object[] removed)
    {
        publication.Declarations.Clear();
        ReadOwnedReplacementDeclarations(child, publication.Table, publication.Declarations);
        var relations = ReadInitialContent(child, publication.Table).ToArray();
        VerifyIncomingContentReferences(relations, removed);
        _writer.VerifyReplacement(_document, publication.Table, child, publication.Declarations, relations, removed);
        if (publication.SelectionRevision != _ownedContentSelectionRevision) { throw new OwnedContentChangedException(); }
        return relations;
    }

    private void VerifyOwnedContentResult(OwnedContentBasis basis, Control? child, int? nextParentRevision)
    {
        if (!IsOwnedContentOwner(basis.Owner, basis.Attachment) ||
            !ReferenceEquals(ReadSlotChild(basis.Owner, basis.Member), child) ||
            !MatchesSlotChild(child, basis, nextParentRevision) ||
            !SplitPaneResultMatches(basis, child) || !TitleBarSlotResultMatches(basis, child) ||
            !TabBodyResultMatches(basis, child) ||
            !SlotDepartureMatches(basis) || !ReferenceEquals(_document.Relationship(basis.Owner, basis.Member), basis.Recorded))
        {
            throw new OwnedContentChangedException();
        }
    }

    private bool MatchesSlotChild(Control? child, OwnedContentBasis basis, int? parentRevision) =>
        child is null || (!child.IsDisposingOrDisposed && child.ParentRevision == parentRevision &&
            child.Window == _original && HasSlotParent(child, basis.Owner, basis.Member));

    private static bool IsDetachedSlotChild(Control child) =>
        child is { Parent: null, Window: null, LogicalToolTipOwner: null };

    private static bool SlotDepartureMatches(OwnedContentBasis basis) =>
        basis.Child is null || !basis.Child.IsDisposingOrDisposed && IsDetachedSlotChild(basis.Child) &&
        basis.Child.ParentRevision == unchecked(basis.ChildParentRevision + 1);

    private void RecordOwnedContentEdit(OwnedContentBasis basis, object[] previous, Control? child, object[] next)
    {
        var before = new OwnedContentState(basis.Child, basis.Recorded, previous);
        var after = new OwnedContentState(child, new(basis.Owner, basis.Member, child), next);
        WriteOwnedContent(basis.Owner, basis.Member, before, after);
        RecordEdit(session => session.ReplayOwnedContent(basis, after, before),
            session => session.ReplayOwnedContent(basis, before, after));
        RefreshOwnedContentSelection(basis.Owner, child);
    }

    private void ReplayOwnedContent(OwnedContentBasis edit, OwnedContentState expected, OwnedContentState next)
    {
        var owner = edit.Owner;
        var member = edit.Member;
        int attachment = edit.Attachment;
        var basis = ReadOwnedContent(owner, member);
        if (!IsOwnedContentOwner(owner, attachment) || !TabBodyViewMatches(edit) || !ReferenceEquals(basis.Child, expected.Child) ||
            !SameSavedOwnedContent(basis.Recorded, expected.Recorded) || next.Child is { IsDisposingOrDisposed: true })
        {
            throw new StaleHistoryException("The authored content slot has changed.");
        }
        if (basis.TitleBarRevision.HasValue && next.Subtree.OfType<Control>().Any(control => control.IsDisposingOrDisposed))
        {
            throw new StaleHistoryException("An authored caption descendant has been disposed.");
        }

        try { AssignOwnedContent(basis, next.Child, expected.Subtree); }
        catch (OwnedContentChangedException failure)
        {
            if (!IsOwnedContentOwner(owner, attachment) || !ReferenceEquals(ReadSlotChild(owner, member), expected.Child) ||
                !SameSavedOwnedContent(_document.Relationship(owner, member), expected.Recorded))
            {
                throw new StaleHistoryException(failure.Message);
            }
            throw;
        }
        WriteOwnedContent(owner, member, expected, next);
        RefreshOwnedContentSelection(owner, next.Child);
    }

    private static bool SameSavedOwnedContent(DesignContentRelation? current, DesignContentRelation? expected) =>
        current is null ? expected is null : expected is not null && ReferenceEquals(current.Value, expected.Value);

    private void WriteOwnedContent(Control owner, DesignMember member, OwnedContentState before, OwnedContentState after)
    {
        _document.RestoreContent(owner, member, after.Recorded);
        _document.Include(before.Subtree, include: false);
        _document.Include(after.Subtree, include: true);
    }

    private void RefreshOwnedContentSelection(Control owner, Control? child)
    {
        _status.Text = string.Empty;
        RefreshTree();
        Select(child ?? owner);
    }

    private readonly record struct OwnedContentBasis(Control Owner, DesignMember Member, int Attachment, Control? Child,
        int? ChildParentRevision, DesignContentRelation? Recorded, SplitPane? Pane, int PaneRevision, int? TitleBarRevision,
        TabBodySite? TabBody);

    private readonly record struct OwnedContentState(Control? Child, DesignContentRelation? Recorded, object[] Subtree);

    private sealed record OwnedReplacementPublication(DesignTable Table, int SelectionRevision, List<DesignDeclaration> Declarations);

    private sealed class OwnedContentChangedException(Exception? inner = null) :
        InvalidOperationException("The content slot changed. Select its current content before editing.", inner);
}
