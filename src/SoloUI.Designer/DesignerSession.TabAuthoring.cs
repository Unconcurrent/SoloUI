using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _tabSelectedIndexMember =
        TabView.DesignInfo.Members.Single(member => member.Name == nameof(TabView.SelectedIndex));
    private static readonly DesignMember _tabPagesMember =
        TabView.DesignInfo.Members.Single(member => member.Name == nameof(TabView.Pages));
    private static readonly DesignMember _tabCanCloseMember =
        TabPage.DesignInfo.Members.Single(member => member.Name == nameof(TabPage.CanClose));
    private Action? _tabIndexObserver;
    private Action? _tabCloseFlagObserver;

    private bool TryAddTabViewRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is TabView view && ReferenceEquals(member, _tabSelectedIndexMember))
        {
            if (_catalog.UsesStockIntegerEditor)
            {
                var row = new TabSelectionRow(this, view, section);
                _tabIndexObserver = row.Refresh;
            }
            else { _tabIndexObserver = AddRegisteredTabRow(view, member, entry, section); }
            return true;
        }
        if (owner is TabPage page && ReferenceEquals(member, _tabCanCloseMember))
        {
            if (_catalog.UsesStockBooleanEditor)
            {
                var row = new BooleanChoiceRow(this, page, member, entry, section, "Cannot close", "Can close");
                _tabCloseFlagObserver = () => row.RefreshOwner(page);
            }
            else { _tabCloseFlagObserver = AddRegisteredTabRow(page, member, entry, section); }
            return true;
        }
        return false;
    }

    private Action? AddRegisteredTabRow(Control owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        try
        {
            if (_catalog.CreateEditor(entry.ValueType, entry.Read(owner), false) is { } editor)
            {
                var row = new RegisteredTabRow(this, owner, member, entry, section, editor);
                return row.Refresh;
            }
        }
        catch (ArgumentException failure) { section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message }); }
        return null;
    }

    private void OnInspectorTabSelectionChanged(TabView view)
    {
        if (ReferenceEquals(_selected, view)) { _tabIndexObserver?.Invoke(); }
    }

    private void OnInspectorTabCloseFlagChanged(TabPage page)
    {
        if (ReferenceEquals(_selected, page)) { _tabCloseFlagObserver?.Invoke(); }
    }

    private TabPage? SavedTabPage(TabView view)
    {
        if (_document.Declaration(view, _tabSelectedIndexMember)?.Value is not int requested) { return null; }
        int index = 0;
        foreach (var page in AuthoredPages(view))
        {
            if (index++ == requested) { return page; }
        }
        return null;
    }

    private int SavedTabOrdinal(TabView view, TabPage target)
    {
        int index = 0;
        foreach (var page in AuthoredPages(view))
        {
            if (ReferenceEquals(page, target)) { return index; }
            index++;
        }
        return -1;
    }

    private IEnumerable<TabPage> AuthoredPages(TabView view)
    {
        if (_document.Relationship(view, _tabPagesMember)?.Value is not IEnumerable<object> pages) { yield break; }
        foreach (var page in pages)
        {
            if (page is TabPage tab && _document.IsIncluded(tab)) { yield return tab; }
        }
    }

    private void SaveTabPage(TabView view, TabPage? page)
    {
        int ordinal = page is null ? -1 : SavedTabOrdinal(view, page);
        _document.Restore(view, _tabSelectedIndexMember, ordinal >= 0 ? new(view, _tabSelectedIndexMember, ordinal) : null);
        OnInspectorTabSelectionChanged(view);
    }

    private static bool IsTabStructure(OwnedPosition position) =>
        position.Owner is TabView && ReferenceEquals(position.Member, _tabPagesMember);

    private TabPage? ReadTabStructureSelection(OwnedPosition position) =>
        IsTabStructure(position) ? SavedTabPage((TabView)position.Owner) : null;

    private void SaveTabStructureSelection(OwnedPosition position, TabPage? page)
    {
        if (IsTabStructure(position)) { SaveTabPage((TabView)position.Owner, page); }
    }

    private TabStructureAdmission? AdmitTabStructure(object owner, DesignMember member, object child) =>
        owner is TabView view && ReferenceEquals(member, _tabPagesMember) && child is TabPage page
            ? new(view, page, view.Attachment, page.Attachment, view.Pages.Count,
                view.DesignPageMembershipRevision, view.DesignPageOrderRevision,
                _document.Relationship(view, member), _document.Declaration(view, _tabSelectedIndexMember))
            : null;

    private void VerifyTabStructureResult(TabStructureAdmission? admission, bool inserting)
    {
        if (admission is not { } operation) { return; }
        var view = operation.View;
        var page = operation.Page;
        int count = operation.Count + (inserting ? 1 : -1);
        if (!IsActive || _showing.IsRetiring || !IsLiveMemberOwner(view, _tabPagesMember) ||
            view.Attachment != operation.ViewAttachment || page.Attachment != unchecked(operation.PageAttachment + 1) ||
            page.IsDisposingOrDisposed || page.Parent != (inserting ? view : null) || view.Pages.Count != count ||
            (view.Pages.IndexOf(page) >= 0) != inserting ||
            view.DesignPageMembershipRevision != unchecked(operation.Membership + 1) ||
            view.DesignPageOrderRevision != unchecked(operation.Order + 1) ||
            _document.Relationship(view, _tabPagesMember) != operation.SavedPages ||
            _document.Declaration(view, _tabSelectedIndexMember) != operation.SavedSelection)
        {
            throw new TabStructureChangedException();
        }
    }

    private sealed class TabStructureChangedException(Exception? inner = null) :
        InvalidOperationException("The application changed the tab pages during the structure edit.", inner);

    private readonly record struct TabStructureAdmission(TabView View, TabPage Page, int ViewAttachment,
        int PageAttachment, int Count, int Membership, int Order, DesignContentRelation? SavedPages, DesignDeclaration? SavedSelection);

    private TabSelectionBasis ReadTabSelectionBasis(TabView view) =>
        new(view.DesignSelectionRevision, view.DesignPageMembershipRevision, SavedTabPage(view));

    private TabSelectionState ReadTabSelection(TabView view) =>
        new(new(view.SelectedPage), new(view.DesignDeclaredPage), SavedTabPage(view));

    private bool EditTabSelection(TabView view, TabPage? target, bool reset, int attachment, Func<bool> isCurrent, Action<string> error)
    {
        try
        {
            VerifyTabOwner(view, attachment, isCurrent);
            if (!reset && target is not null && SavedTabOrdinal(view, target) < 0)
            {
                throw new ArgumentException("Choose a live page that also belongs to the authored tab view.");
            }
            var before = ReadTabSelection(view);
            var selected = reset && view.Pages.Count != 0 ? view.Pages[0] : target;
            var desired = new TabSelectionState(new(selected), new(reset ? null : target), reset ? null : target);
            PublishTabSelection(view, attachment, before, desired, isCurrent);
            if (before != desired)
            {
                RecordEdit(session => session.PublishTabSelection(view, attachment, desired, before),
                    session => session.PublishTabSelection(view, attachment, before, desired));
            }
            error(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (isCurrent()) { error(failure.Message); }
            return false;
        }
    }

    private void PublishTabSelection(TabView view, int attachment, TabSelectionState expected, TabSelectionState desired,
        Func<bool>? isCurrent = null)
    {
        VerifyTabOwner(view, attachment, isCurrent);
        if (ReadTabSelection(view) != expected || !desired.Selected.IsCurrent(view) || !desired.Declared.IsCurrent(view) ||
            desired.Saved is { } saved && SavedTabOrdinal(view, saved) < 0)
        {
            throw new StaleHistoryException("The live or authored tab selection changed.");
        }
        int membership = view.DesignPageMembershipRevision;
        int revision = view.DesignSelectionRevision;
        if (expected.Selected != desired.Selected) { revision = unchecked(revision + 1); }
        if (expected.Declared != desired.Declared) { revision = unchecked(revision + 1); }
        view.RestoreDesignSelection(desired.Selected.Page, desired.Declared.Page);
        VerifyTabOwner(view, attachment, isCurrent);
        if (view.DesignPageMembershipRevision != membership || view.DesignSelectionRevision != revision ||
            ReadTabSelection(view) != desired with { Saved = expected.Saved })
        {
            throw new StaleHistoryException("The application changed the tab selection during the edit.");
        }
        SaveTabPage(view, desired.Saved);
    }

    private void VerifyTabOwner(TabView view, int attachment, Func<bool>? isCurrent)
    {
        VerifyHistoryOwner(view, _tabSelectedIndexMember);
        if (view.Attachment != attachment || isCurrent?.Invoke() == false) { throw new StaleHistoryException(_retiredObjectMessage); }
    }

    private readonly record struct TabPageStamp(TabPage? Page, int Attachment)
    {
        internal TabPageStamp(TabPage? page) : this(page, page?.Attachment ?? 0) { }
        internal bool IsCurrent(TabView view) => Page is null || Page.Parent == view && Page.Attachment == Attachment;
    }

    private readonly record struct TabSelectionBasis(int SelectionRevision, int MembershipRevision, TabPage? Saved);
    private readonly record struct TabSelectionState(TabPageStamp Selected, TabPageStamp Declared, TabPage? Saved);
    private readonly record struct TabCloseBasis(int Revision, DesignDeclaration? Saved);

    private TabCloseBasis ReadTabCloseBasis(TabPage page) =>
        new(page.DesignCanCloseRevision, _document.Declaration(page, _tabCanCloseMember));

    private bool EditTabClose(TabPage page, IDesignValue entry, Control row, StackPanel section,
        Action<string> error, bool? value, int attachment)
    {
        if (page.Attachment != attachment) { error(_retiredObjectMessage); return false; }
        bool expected = value.GetValueOrDefault();
        int revision = unchecked(page.DesignCanCloseRevision + (page.CanClose == expected ? 0 : 1));
        return EditValue(page, _tabCanCloseMember, entry, row, section, error, () =>
        {
            if (value.HasValue) { entry.SetValue(page, expected); }
            else { entry.Reset(page); }
            if (page.CanClose != expected || page.DesignCanCloseRevision != revision)
            {
                throw new InvalidOperationException("The application changed close eligibility during the edit.");
            }
        }, ownerAttachment: attachment);
    }
}
