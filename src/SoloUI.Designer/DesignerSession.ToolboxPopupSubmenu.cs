using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private PopupSubmenuHover? _popupSubmenuHover;
    private PopupMenuToolboxSite? _popupSubmenuCue;
    private ulong _popupCueRevision;

    private bool UsesPopupMenuToolbox(DesignCatalog.ToolboxEntry entry) =>
        UsesEmptySubmenuCard(entry) || UsesStockMenuTitle(entry);

    private void ConnectPopupToolbox(DesignSurface surface)
    {
        surface.PopupInput = OnDesignPopupInput;
        surface.OwnsToolboxPopup = OwnsLiveToolboxPopup;
        surface.ToolboxFocusLeft = () => CloseDesignMenus(0);
        surface.ToolboxPopupPointerLeft = LeavePopupSubmenu;
        surface.PopupLayoutSettled = CompletePopupHeightHistory;
    }

    private DesignMenuShowing? CurrentToolboxMenu()
    {
        RetireStaleDesignMenus();
        return _designMenus.Count == 0 ? null : _designMenus[^1];
    }

    private bool OwnsLiveToolboxPopup(Popup popup) =>
        _designMenus.Any(showing => showing.Popup == popup && IsCurrentDesignMenu(showing));

    private bool HandlePopupSubmenuPointer(Popup popup, PointerEventArgs pointer, DesignSurface surface)
    {
        if (_placementCard is not { } card || !UsesPopupMenuToolbox(card.Entry) ||
            CurrentToolboxMenu() is not { } showing || showing.Popup != popup) { return false; }
        if (pointer.OutsideSurface)
        {
            ClearPopupSubmenuCue(showing.Host);
            return true;
        }
        if (_popupSubmenuHover is null) { HideArmedToolboxProjection(); }
        var hover = new PopupSubmenuHover(showing, pointer.WindowPosition);
        _popupSubmenuHover = hover;
        RefreshPopupSubmenuCue();
        if (pointer.Button == PointerButton.Left && pointer.Buttons == PointerButtons.Left &&
            pointer.Modifiers == KeyModifiers.None && showing.Host.Root.Router.IsCurrentDesignPress(surface, pointer) &&
            PlacePopupMenuToolbox(card, showing, hover.Point, () => _placementCard == card && CanUseSpecimen(card), _popupSubmenuCue))
        {
            _ = CancelToolboxPlacement();
        }
        return true;
    }

    private void ObservePopupSubmenuDrag(ToolboxPress press, DesignMenuShowing showing, ToolboxDrag receipt, PointF? point)
    {
        if (!receipt.Targets(showing.Host)) { return; }
        if (point is { } position && receipt.AimedAt(showing.Host) && IsToolboxPressLive(press))
        {
            _popupSubmenuHover = new(showing, position, press, receipt);
            RefreshPopupSubmenuCue();
        }
        else if (ReferenceEquals(_popupSubmenuHover?.Receipt, receipt))
        {
            if (receipt.AimedAt(showing.Host)) { press.PopupSubmenuTarget = null; }
            ClearPopupSubmenuCue(showing.Host, keepGrowth: receipt.IsDelivering);
        }
        else if (ReferenceEquals(_popupMenuGrowth?.Receipt, receipt) && !receipt.IsDelivering) { EndPopupMenuGrowth(keep: false); }
    }

    private void RefreshPopupSubmenuCue()
    {
        if (_popupSubmenuHover is not { } hover) { return; }
        var host = hover.Showing.Host;
        if (!IsCurrentDesignMenu(hover.Showing) || hover.Press is { } press &&
            (!IsToolboxPressLive(press) || hover.Receipt?.AimedAt(host) != true))
        {
            ClearPopupSubmenuCue(host);
            return;
        }

        var card = hover.Press?.Card ?? _placementCard;
        var site = card is null ? null : ReadPopupMenuToolboxSite(card, hover);
        if (hover.Press is { } livePress) { livePress.PopupSubmenuTarget = site; }
        hover.Receipt?.SetProjection(site.HasValue);
        if (_popupSubmenuCue == site) { return; }
        _popupSubmenuCue = site;
        var paint = site?.ReadPaint(host, ++_popupCueRevision);
        if (site?.Row is { Growth: { } growth }) { growth.CueRevision = paint?.Revision; }
        _surface?.PresentToolboxPopup(paint);
    }

    private void LeavePopupSubmenu(SurfaceRoot surface)
    {
        if (surface.Root is Popup && surface.Host is { } host && _popupSubmenuHover is { Receipt: null })
        {
            ClearPopupSubmenuCue(host);
        }
    }

    private void ClearPopupSubmenuCue(WindowHost? host = null, bool keepGrowth = false)
    {
        if (!keepGrowth && (host is null || _popupMenuGrowth?.Request.Host == host)) { EndPopupMenuGrowth(keep: false); }
        if (_popupSubmenuHover is not { } hover || host is not null && hover.Showing.Host != host) { return; }
        hover.Receipt?.SetProjection(false);
        _popupSubmenuHover = null;
        _popupSubmenuCue = null;
        _attemptedPopupMenuGrowth = false;
        _surface?.PresentToolboxPopup(null);
    }

    private PopupSubmenuSite? ReadPopupSubmenuSite(DesignMenuShowing showing, PointF point, Menu? assigned = null)
    {
        var host = showing.Host;
        if (!IsCurrentDesignMenu(showing) || !host.IsConfigured ||
            host.Root.Router.HitTest(point) is not MenuItem title || !ReferenceEquals(title.Parent, showing.Menu) ||
            !CanRevealMenuItem(title) || !ReferenceEquals(title.Submenu, assigned) ||
            _document.Relationship(title, _submenuSlot)?.Value is not null ||
            ReadEmptyToolboxCard(host, title, "Menu") is not { } cue)
        {
            return null;
        }
        return new(title, title.Attachment, title.ParentRevision, cue);
    }

    private bool PlacePopupSubmenu(DesignMenuShowing showing, PointF point, Func<bool> current, PopupSubmenuSite? site)
    {
        if (site is not { } expected || !current() || ReadPopupSubmenuSite(showing, point) != expected)
        {
            _status.Text = "Choose a visible menu item with a vacant submenu and room for the Menu card.";
            return false;
        }
        return InstallSubmenu(ReadSubmenuBasis(expected.Title, selection: null), Menu.DesignInfo, candidate =>
        {
            if (!current() || !IsCurrentDesignMenu(showing)) { return false; }
            if (candidate is not null) { showing.Host.Frame.SettleCurrentLayout(showing.Host.Root); }
            return ReadPopupSubmenuSite(showing, point, candidate) == expected;
        });
    }

    private PopupMenuToolboxSite? ReadPopupMenuToolboxSite(ToolboxCard card, PopupSubmenuHover hover)
    {
        if (UsesStockMenuTitle(card.Entry))
        {
            return ReadPopupMenuItemSite(card, hover.Showing, hover.Point, hover) is { } row ? new(null, row) : null;
        }
        return ReadPopupSubmenuSite(hover.Showing, hover.Point) is { } submenu ? new(submenu, null) : null;
    }

    private bool PlacePopupMenuToolbox(
        ToolboxCard card, DesignMenuShowing showing, PointF point, Func<bool> current, PopupMenuToolboxSite? site)
    {
        return UsesStockMenuTitle(card.Entry)
            ? PlacePopupMenuItem(card, showing, point, current, site?.Row)
            : PlacePopupSubmenu(showing, point, current, site?.Submenu);
    }

    private readonly record struct PopupMenuToolboxSite(PopupSubmenuSite? Submenu, PopupMenuItemSite? Row)
    {
        internal ToolboxPopupPaint? ReadPaint(WindowHost host, ulong revision)
        {
            if (Row is { } row) { return new(host, row.Bounds, revision, row.ReadPaint(), null); }
            return Submenu is { Cue: var cue } ? new(host, cue.Damage, revision, null, cue.ForPopup()) : null;
        }
    }

    private readonly record struct PopupSubmenuSite(MenuItem Title, int Attachment, int ParentRevision, ContextMenuToolboxCue Cue);
    private sealed record PopupSubmenuHover(
        DesignMenuShowing Showing, PointF Point, ToolboxPress? Press = null, ToolboxDrag? Receipt = null);
}
