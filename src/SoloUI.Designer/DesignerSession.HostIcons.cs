using SoloUI.Controls;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _menuItemIconMember =
        MenuItem.DesignInfo.Members.Single(static member => member.Name == nameof(MenuItem.Icon));
    private static readonly DesignMember _tabPageIconMember =
        TabPage.DesignInfo.Members.Single(static member => member.Name == nameof(TabPage.Icon));
    private static readonly DesignMember _treeNodeIconMember =
        TreeNode.DesignInfo.Members.Single(static member => member.Name == nameof(TreeNode.Icon));
    private static readonly DesignMember _windowIconMember =
        Window.DesignInfo.Members.Single(static member => member.Name == nameof(Window.Icon));

    private bool TryAddIconReferenceRow(object owner, DesignMember member, StackPanel section)
    {
        if (ReferenceEquals(owner, _original) && ReferenceEquals(member, _windowIconMember))
        {
            _iconRows.Add(new(this, _original, member, section, () => _original.Attachment,
                () => _original.EffectiveTheme.Foreground));
            return true;
        }
        if (owner is TabPage page && ReferenceEquals(member, _tabPageIconMember))
        {
            _iconRows.Add(new(this, page, member, section, () => page.Attachment,
                () => TabStrip.ArtworkTint(page.EffectiveTheme, (page.Parent as TabView)?.SelectedPage == page)));
            return true;
        }
        if (owner is TreeNode node && ReferenceEquals(member, _treeNodeIconMember))
        {
            _iconRows.Add(new(this, node, member, section, () => node.Membership,
                () => node.Tree is { } tree ? tree.RowForeground(tree.EffectiveTheme) : _original.EffectiveTheme.Foreground));
            return true;
        }
        return false;
    }

    private bool IsLiveMemberOwner(object owner, DesignMember? member) => owner switch
    {
        MenuItem item when ReferenceEquals(member, _menuItemIconMember) || IsMenuValueMember(member) =>
            IsLiveMenuChildOwner(item, menuStructure: ReferenceEquals(member, _menuTextMember)),
        Separator { Parent: Menu } rule when _catalog.UsesStockOrientationEditor && ReferenceEquals(member, _separatorOrientation) =>
            IsLiveMenuChildOwner(rule),
        _ => IsLiveAuthoringOwner(owner),
    };

    private bool IsLiveMenuChildOwner(Control item, List<MenuValueEdge>? edges = null, bool menuStructure = false)
    {
        if (_original.Host != _showing || _showing.IsRetiring) { return false; }
        Control current = item;
        while (_document.IsIncluded(current) && !current.IsDisposingOrDisposed)
        {
            if (ReferenceEquals(current, _original)) { return true; }
            if (current.Window is { } window && !ReferenceEquals(window, _original)) { return false; }
            var position = FindOwner(current);
            if (position is null)
            {
                return menuStructure && current is ContextMenu context && IsReachableMenuContext(context);
            }
            if (position is not { Owner: Control parent } edge || !IsLivePosition(edge)) { return false; }
            if (!IsLiveMenuPresentation(current, parent, edge.Member, menuStructure)) { return false; }
            edges?.Add(new(current, edge.Member, parent, ReadMenuEdgeRevision(current, parent)));
            current = parent;
        }
        return false;
    }

    private static bool IsLiveMenuPresentation(Control child, Control parent, DesignMember member, bool menuStructure)
    {
        if (child is Menu menu && parent is MenuItem title)
        {
            return ReferenceEquals(menu.OwnerItem, title) && ReferenceEquals(title.Submenu, menu) && IsMenuChildPresentation(menu, title);
        }
        if (menuStructure && MenuCollectionOf(parent, member) is not null) { return ReferenceEquals(child.Parent, parent); }
        return child.Window is not null || child is MenuItem or Separator && parent is Menu && ReferenceEquals(child.Parent, parent);
    }

    private static bool IsMenuChildPresentation(Menu menu, MenuItem title) =>
        menu.ShowingPopup is { } popup ? popup.PresentsBorrowedContent(menu, title)
            : menu.Parent is null && menu.Window is null && menu.Surface is null;

    private bool EditIconReference(object owner, DesignMember member, IDesignContent entry, Icon? requested,
        Control row, StackPanel section, Action<string> showError)
    {
        if (!CanEdit(owner, row, section, showError)) { return false; }
        try
        {
            var before = ReadIconReference(owner, member, entry);
            VerifyReferenceOwnerAndTarget(owner, requested);
            entry.Assign(owner, requested);
            if (!CanEdit(owner, row, section, showError)) { return false; }
            var live = entry.Read(owner) as Icon;
            VerifyReferenceOwnerAndTarget(owner, live);
            _document.RecordContent(owner, member, live);
            var after = ReadIconReference(owner, member, entry);
            if (before != after)
            {
                RecordEdit(session => session.RestoreIconReference(owner, member, entry, after, before),
                    session => session.RestoreIconReference(owner, member, entry, before, after));
            }
            showError(string.Empty);
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
        {
            if (IsInspectorControlCurrent(owner, row, section)) { showError(failure.Message); }
            return false;
        }
    }

    private IconReferenceSnapshot ReadIconReference(object owner, DesignMember member, IDesignContent entry) =>
        new(entry.Read(owner) as Icon, _document.Relationship(owner, member));

    private void RestoreIconReference(object owner, DesignMember member, IDesignContent entry, IconReferenceSnapshot expected,
        IconReferenceSnapshot next)
    {
        VerifyHistoryOwner(owner);
        if (ReadIconReference(owner, member, entry) != expected)
        {
            throw new StaleHistoryException("The reference changed outside the designer.");
        }
        VerifyReferenceOwnerAndTarget(owner, next.Live);
        VerifyReferenceOwnerAndTarget(owner, next.Recorded?.Value);
        entry.Assign(owner, next.Live);
        VerifyAuthoringOwner(owner);
        _document.RestoreContent(owner, member, next.Recorded);
    }

    private readonly record struct IconReferenceSnapshot(Icon? Live, DesignContentRelation? Recorded);
}
