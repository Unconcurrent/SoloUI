using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _tabContentSlot =
        TabPage.DesignInfo.Members.Single(static member => member.Name == nameof(TabPage.Content));

    private TabPage? FindVacantTabBody(Control hit, DesignTable table)
    {
        if (_catalog.Toolbox.FirstOrDefault(item => ReferenceEquals(item.Table, table))?.Type is not { } childType) { return null; }
        return ReadToolboxPlacementSite(hit, childType) is { } site && ReferenceEquals(site.Member, _tabContentSlot)
            ? site.Owner as TabPage : null;
    }

    private static TabBodySite? ReadTabBodySite(Control owner, DesignMember member)
    {
        if (!ReferenceEquals(member, _tabContentSlot) || owner is not TabPage page) { return null; }
        var view = page.Parent as TabView;
        return new(view, view?.Attachment ?? 0, page.PublicChildrenRevision);
    }

    private static bool TabBodyViewMatches(OwnedContentBasis basis) =>
        basis.TabBody is not { } site ||
        ReferenceEquals(basis.Owner.Parent as TabView, site.View) && (site.View?.Attachment ?? 0) == site.ViewAttachment;

    private static bool TabBodySiteMatches(OwnedContentBasis basis, int mutations) =>
        basis.TabBody is not { } site ||
        TabBodyViewMatches(basis) && basis.Owner.PublicChildrenRevision == unchecked(site.Revision + mutations);

    private static bool TabBodyResultMatches(OwnedContentBasis basis, Control? child) =>
        TabBodySiteMatches(basis, (basis.Child is null ? 0 : 1) + (child is null ? 0 : 1));

    private readonly record struct TabBodySite(TabView? View, int ViewAttachment, int Revision);
}
