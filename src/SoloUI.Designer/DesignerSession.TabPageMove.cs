using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private TabStructureSelection? _tabStructureSelection;

    private bool SelectTabStructure(object selected)
    {
        _tabStructureSelection = null;
        if (selected is TabView view)
        {
            _tabStructureSelection = new(view, view, view.Attachment, view.Attachment);
            return false;
        }
        if (selected is not TabPage { Parent: TabView owner } page ||
            FindOwner(page) is not { With: object[] order } position || !IsTabStructure(position) ||
            !ReferenceEquals(position.Owner, owner))
        {
            return false;
        }

        _tabStructureSelection = new(owner, page, owner.Attachment, page.Attachment);
        int index = Array.FindIndex(order, item => ReferenceEquals(item, page));
        bool current = TabOrderMatches(owner, order);
        _ownedChildEarlier.Name = "MoveTabEarlier";
        _ownedChildLater.Name = "MoveTabLater";
        _ownedChildActions.Visible = true;
        _ownedChildEarlier.Enabled = current && index > 0;
        _ownedChildLater.Enabled = current && index >= 0 && index + 1 < order.Length;
        return true;
    }

    private bool IsCurrentTabStructure(TabStructureSelection selection) =>
        ReferenceEquals(_tabStructureSelection, selection) && ReferenceEquals(_selected, selection.Item) &&
        selection.Item.Attachment == selection.ItemAttachment && IsCurrentTabView(selection.View, selection.ViewAttachment);

    private bool IsCurrentTabView(TabView view, int attachment) =>
        IsActive && !_showing.IsRetiring && view.Attachment == attachment && IsLiveAuthoringOwner(view);

    private static int? ReadTabStructureAttachment(object owner, DesignMember member) =>
        owner is TabView view && ReferenceEquals(member, _tabPagesMember) ? view.Attachment : null;

    private bool CanUseTabStructure(OwnedPosition position)
    {
        if (!IsTabStructure(position) || _tabStructureSelection is { } basis && ReferenceEquals(basis.Item, position.Child) &&
            ReferenceEquals(basis.View, position.Owner) && IsCurrentTabStructure(basis)) { return true; }
        _status.Text = "The tab relationship changed. Select its current page before editing.";
        return false;
    }

    private bool TabOrderMatches(TabView view, IEnumerable<object> expected) =>
        DeclaredChildren(view, _tabPagesMember).SequenceEqual(expected, ReferenceEqualityComparer.Instance) &&
        view.Pages.Where(_document.IsIncluded).SequenceEqual(expected, ReferenceEqualityComparer.Instance);

    private ValueTask MoveSelectedTabPage(TabStructureSelection basis, TabPage page, int direction)
    {
        if (!IsCurrentTabStructure(basis)) { return default; }
        var before = DeclaredChildren(basis.View, _tabPagesMember);
        int from = Array.FindIndex(before, item => ReferenceEquals(item, page));
        int to = from + direction;
        if (from < 0 || (uint)to >= (uint)before.Length) { return default; }
        var neighbor = (TabPage)before[to];
        var after = (object[])before.Clone();
        (after[from], after[to]) = (after[to], after[from]);
        var move = new TabPageMove(basis.View, basis.ViewAttachment, CaptureTabHistory(page), CaptureTabHistory(neighbor));
        try
        {
            PublishTabPageMove(move, before, after);
            RecordEdit(session => session.PublishTabPageMove(move, after, before),
                session => session.PublishTabPageMove(move, before, after));
        }
        catch (InvalidOperationException failure)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
        return default;
    }

    private void PublishTabPageMove(TabPageMove move, object[] expected, object[] desired)
    {
        var view = move.View;
        if (!IsCurrentTabView(view, move.Attachment) || !TabOrderMatches(view, expected) ||
            !IsCurrentTabHistory(move.Page) || !IsCurrentTabHistory(move.Neighbor))
        {
            throw new StaleHistoryException("The authored tab order changed outside the designer.");
        }
        var saved = _document.Declaration(view, _tabSelectedIndexMember);
        var selected = SavedTabPage(view);
        int membership = view.DesignPageMembershipRevision;
        int order = view.DesignPageOrderRevision;
        var page = move.Page.Page;
        var neighbor = move.Neighbor.Page;
        try { view.SwapPages(view.Pages.IndexOf(page), view.Pages.IndexOf(neighbor)); }
        catch (Exception failure) when (failure is not OutOfMemoryException) { throw new TabStructureChangedException(failure); }

        if (!IsCurrentTabView(view, move.Attachment) || view.DesignPageMembershipRevision != membership ||
            view.DesignPageOrderRevision != unchecked(order + 1) || !IsCurrentTabHistory(move.Page) ||
            !IsCurrentTabHistory(move.Neighbor) || _document.Declaration(view, _tabSelectedIndexMember) != saved ||
            !DeclaredChildren(view, _tabPagesMember).SequenceEqual(expected, ReferenceEqualityComparer.Instance) ||
            !view.Pages.Where(_document.IsIncluded).SequenceEqual(desired, ReferenceEqualityComparer.Instance))
        {
            throw new TabStructureChangedException();
        }
        _document.RecordContent(view, _tabPagesMember, desired);
        SaveTabPage(view, selected);
        _status.Text = string.Empty;
        RefreshTree();
        Select(page);
    }

    private sealed record TabStructureSelection(TabView View, Control Item, int ViewAttachment, int ItemAttachment);
    private readonly record struct TabPageMove(TabView View, int Attachment, TabHistoryMembership Page, TabHistoryMembership Neighbor);
}
