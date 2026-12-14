using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _popupMenuItemRefusal = "Choose a visible menu with room for another item at its current size.";
    private PopupMenuGrowth? _popupMenuGrowth;
    private bool _attemptedPopupMenuGrowth;

    private PopupMenuItemSite? ReadPopupMenuItemSite(
        ToolboxCard card, DesignMenuShowing showing, PointF point, PopupSubmenuHover? hover = null)
    {
        var host = showing.Host;
        var menu = showing.Menu;
        if (!IsCurrentDesignMenu(showing) || !host.IsConfigured || !menu.CanTakeInput ||
            host.Root.Router.HitTest(point) is not { } hit || !(hit == menu || hit.Parent == menu) ||
            card.Example?.Root is not MenuBar { Controls.Count: 1 } sample || sample.Controls[0] is not MenuItem specimen)
        {
            return null;
        }
        var (bounds, desired) = menu.ReadToolboxRow(specimen);
        if (bounds.Width <= 0 || bounds.Height <= 0) { return null; }
        PopupMenuGrowth? growth = null;
        if (desired != menu.DesiredSize)
        {
            growth = ReadPopupMenuGrowth(showing, desired, hover);
            if (growth is null) { return null; }
        }
        else if (!CanUseStablePopupSize(showing, hover))
        {
            return null;
        }
        var clip = WindowFrame.ClipOf(menu);
        if (!clip.Contains(bounds))
        {
            if (growth is not null && hover is not null) { EndPopupMenuGrowth(keep: false); }
            return null;
        }
        return new(menu, specimen, bounds, clip, menu.PhysicalBounds, desired, menu.Attachment, menu.PublicChildrenRevision, growth);
    }

    private bool CanUseStablePopupSize(DesignMenuShowing showing, PopupSubmenuHover? hover)
    {
        if (_popupMenuGrowth?.Request.Host == showing.Host)
        {
            if (hover is not null) { EndPopupMenuGrowth(keep: false); }
            return false;
        }
        return showing.Popup.HasConfirmedToolboxPlacement(showing.Host);
    }

    private bool PlacePopupMenuItem(ToolboxCard card, DesignMenuShowing showing, PointF point,
        Func<bool> isCurrent, PopupMenuItemSite? site)
    {
        bool placed = false;
        try
        {
            placed = TryPlacePopupMenuItem(card, showing, point, isCurrent, site);
            return placed;
        }
        finally
        {
            EndPopupMenuGrowth(keep: placed && site?.Growth is not null);
        }
    }

    private bool TryPlacePopupMenuItem(ToolboxCard card, DesignMenuShowing showing, PointF point,
        Func<bool> isCurrent, PopupMenuItemSite? site)
    {
        if (site is not { } expected || !isCurrent() || ReadPopupMenuItemSite(card, showing, point) != expected ||
            expected.Growth is { } growth && !HasPresentedPopupGrowth(growth))
        {
            _status.Text = _popupMenuItemRefusal;
            return false;
        }

        var menu = expected.Menu;
        var child = CreateToolboxMenuItem();
        var table = card.Entry.Table;
        List<DesignDeclaration> initial = [];
        ReadOwnedReplacementDeclarations(child, table, initial);
        Exception? refusal = null;
        try
        {
            var edit = CaptureMenuEdit(new(menu, _menuControls, menu.Controls), trackSelection: false);
            var beforeSize = menu.DesiredSize;
            var peers = edit.Live.Select(static row => row.PhysicalBounds).ToArray();
            VerifyToolboxFactory(table, child);
            int index = edit.Live.Length;
            if (TryInsert(menu, _menuControls, child, out refusal, index, edit) is { } position)
            {
                showing.Host.Frame.SettleCurrentLayout(showing.Host.Root);
                VerifyMenuInsertion(edit, child, index, revision: 0);
                VerifyPopupMenuItem(showing, expected, child, isCurrent);
                if (!edit.Live.Select(static row => row.PhysicalBounds).SequenceEqual(peers) ||
                    !MatchesToolboxDeclarations(child, table, initial)) { throw new OwnedChildStructureChangedException(); }
                VerifyToolboxFactory(table, child);
                var height = expected.Growth is null ? null : new PopupMenuHeightHistory(position, beforeSize, expected.DesiredSize);
                PublishPlacedInstance(position, child, table, height);
                return true;
            }
        }
        catch (InvalidOperationException failure) { refusal = failure; }
        RefuseMenuToolboxItem(menu, menu.Controls, expected.Attachment, child, initial, refusal, _popupMenuItemRefusal);
        return false;
    }

    private void VerifyPopupMenuItem(DesignMenuShowing showing, PopupMenuItemSite site, MenuItem child, Func<bool> isCurrent)
    {
        var menu = site.Menu;
        if (!isCurrent() || !IsCurrentDesignMenu(showing) || menu.Attachment != site.Attachment ||
            menu.PublicChildrenRevision != unchecked(site.Revision + 1) || menu.DesiredSize != site.DesiredSize ||
            menu.PhysicalBounds != site.OwnerBounds || WindowFrame.ClipOf(menu) != site.Clip ||
            child.PhysicalBounds != site.Bounds || WindowFrame.ClipOf(child) != site.Bounds ||
            child.Submenu is not null || child.ToolTip is not null || child.ContextMenu is not null)
        {
            throw new OwnedChildStructureChangedException();
        }
        if (site.Growth is { } growth && !HasPresentedPopupGrowth(growth)) { throw new OwnedChildStructureChangedException(); }
    }

    private readonly record struct PopupMenuItemSite(Menu Menu, MenuItem Specimen, Rectangle Bounds, Rectangle Clip, Rectangle OwnerBounds,
        SizeF DesiredSize, int Attachment, int Revision, PopupMenuGrowth? Growth)
    {
        internal ToolboxPopupRow ReadPaint()
        {
            float scale = Menu.Surface!.Scale;
            var rect = new RectangleF(LayoutRounding.LogicalEdge(Bounds.X, scale), LayoutRounding.LogicalEdge(Bounds.Y, scale),
                LayoutRounding.LogicalEdge(Bounds.Width, scale), LayoutRounding.LogicalEdge(Bounds.Height, scale));
            return new(Menu, Specimen, rect, Clip);
        }
    }
}
