using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private PopupMenuGrowth? ReadPopupMenuGrowth(DesignMenuShowing showing, SizeF desired, PopupSubmenuHover? hover)
    {
        if (_popupMenuGrowth is null && hover is not null) { BeginPopupMenuGrowth(showing, desired, hover.Receipt); }
        if (_popupMenuGrowth is not { } growth) { return null; }

        var state = growth.Popup.ReadToolboxGrowth(growth.Request);
        if (growth.Popup != showing.Popup || growth.Request.Host != showing.Host || growth.DesiredSize != desired ||
            hover is not null && growth.Receipt != hover.Receipt || state == Popup.ToolboxGrowthState.Refused)
        {
            if (hover is not null) { EndPopupMenuGrowth(keep: false); }
            return null;
        }
        return state == Popup.ToolboxGrowthState.Confirmed ? growth : null;
    }

    private void BeginPopupMenuGrowth(DesignMenuShowing showing, SizeF desired, ToolboxDrag? receipt)
    {
        if (_attemptedPopupMenuGrowth) { return; }
        _attemptedPopupMenuGrowth = true;
        var menu = showing.Menu;
        if (desired.Width != menu.DesiredSize.Width || desired.Height <= menu.DesiredSize.Height) { return; }
        if (!HasStockPopupRows(menu)) { return; }
        if (showing.Popup.BeginToolboxGrowth(showing.Host, desired) is { } request)
        {
            _popupMenuGrowth = new(showing.Popup, request, desired, receipt);
        }
    }

    private bool HasPresentedPopupGrowth(PopupMenuGrowth growth) =>
        _popupMenuGrowth == growth && growth.CueRevision is { } revision &&
        growth.Request.Host.Frame.PresentedToolboxPopupRevision == revision &&
        growth.Popup.ReadToolboxGrowth(growth.Request) == Popup.ToolboxGrowthState.Confirmed;

    private void EndPopupMenuGrowth(bool keep)
    {
        if (_popupMenuGrowth is not { } growth) { return; }
        _popupMenuGrowth = null;
        growth.Popup.EndToolboxGrowth(growth.Request, keep);
    }

    private static bool HasStockPopupRows(Menu menu)
    {
        foreach (var row in menu.PublicChildren)
        {
            if (row.GetType() != typeof(MenuItem) && row.GetType() != typeof(Separator)) { return false; }
        }
        return true;
    }

    private sealed record PopupMenuGrowth(Popup Popup, Popup.ToolboxGrowth Request, SizeF DesiredSize, ToolboxDrag? Receipt)
    {
        internal ulong? CueRevision { get; set; }
    }
}
