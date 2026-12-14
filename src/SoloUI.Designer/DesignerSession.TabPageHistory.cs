using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private TabHistoryMembership CaptureTabHistory(TabPage page)
    {
        if (!_history.TabPages.TryGetValue(page, out var membership) || membership.Attachment != page.Attachment)
        {
            membership = new(page);
            _history.TabPages[page] = membership;
        }
        return membership;
    }

    private bool IsCurrentTabHistory(TabHistoryMembership membership) =>
        membership.Page.Attachment == membership.Attachment &&
        _history.TabPages.TryGetValue(membership.Page, out var current) && ReferenceEquals(membership, current);

    private OwnedPosition TrackTabHistory(OwnedPosition position) =>
        position.TabAttachment.HasValue && position.Child is TabPage page
            ? position with { TabMembership = CaptureTabHistory(page) }
            : position;

    private bool VerifyTabStructureReplay(OwnedPosition position, object? expected)
    {
        if (position.TabAttachment is not int attachment || position.Owner is not TabView view || expected is not object[] tabs)
        {
            return false;
        }
        if (!IsCurrentTabView(view, attachment) || !TabOrderMatches(view, tabs))
        {
            throw new StaleHistoryException("The authored tab order changed outside the designer.");
        }
        if (ReferenceEquals(expected, position.With) && position.TabMembership is { } membership && !IsCurrentTabHistory(membership))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
        return true;
    }

    private static void RememberReinsertedTab(OwnedPosition position)
    {
        if (position.TabMembership is { } membership) { membership.Attachment = membership.Page.Attachment; }
    }

    private sealed class TabHistoryMembership(TabPage page)
    {
        internal TabPage Page { get; } = page;
        internal int Attachment { get; set; } = page.Attachment;
    }
}
