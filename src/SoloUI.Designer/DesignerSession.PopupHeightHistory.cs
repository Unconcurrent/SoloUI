using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _popupHeightRefusal = "The open menu could not confirm its new height. The history entry can be retried.";
    private PendingPopupHeightHistory? _pendingPopupHeightHistory;

    private bool TryQueuePopupHeightHistory(Stack<EditOperation> from, Stack<EditOperation> to, EditOperation entry, bool forward)
    {
        if (entry.PopupHeight is not { Position.Owner: Menu menu } height || menu.ShowingPopup is not { } popup) { return false; }
        _status.Text = string.Empty;
        try
        {
            var showing = _designMenus.Find(candidate => candidate.Popup == popup);
            if (showing.Host is null || !IsCurrentDesignMenu(showing)) { throw new InvalidOperationException(_popupHeightRefusal); }
            _ = ReadOpenPopupReplay(height, forward);
            var expected = forward ? height.Before : height.After;
            var desired = forward ? height.After : height.Before;
            if (popup.BeginToolboxResize(showing.Host, desired, expected) is not { } request)
            {
                throw new InvalidOperationException(_popupHeightRefusal);
            }
            _pendingPopupHeightHistory = new(from, to, entry, forward, height, showing, request);
        }
        catch (InvalidOperationException failure) { _status.Text = failure.Message; }
        return true;
    }

    private void CompletePopupHeightHistory(WindowHost host)
    {
        if (_pendingPopupHeightHistory is not { } pending || pending.Showing.Host != host) { return; }
        var popup = pending.Showing.Popup;
        var state = popup.ReadToolboxGrowth(pending.Request);
        if (!IsCurrentPopupHistory(pending) || state == Popup.ToolboxGrowthState.Refused)
        {
            CancelPopupHeightHistory(host);
            if (IsActive) { _status.Text = _popupHeightRefusal; }
            return;
        }
        if (state == Popup.ToolboxGrowthState.Pending) { return; }

        bool applied = false;
        try
        {
            applied = ReplayHistoryEntry(pending.From, pending.To, pending.Entry, pending.Forward, () => ReplayOpenPopupHeight(pending));
        }
        finally
        {
            if (_pendingPopupHeightHistory == pending)
            {
                _pendingPopupHeightHistory = null;
                popup.EndToolboxGrowth(pending.Request, keep: applied);
            }
        }
    }

    private bool IsCurrentPopupHistory(PendingPopupHeightHistory pending) =>
        _pendingPopupHeightHistory == pending && pending.From.TryPeek(out var current) &&
        current == pending.Entry && _designMenus.Contains(pending.Showing) && IsCurrentDesignMenu(pending.Showing);

    private void CancelPopupHeightHistory(WindowHost? host = null)
    {
        if (_pendingPopupHeightHistory is not { } pending || host is not null && pending.Showing.Host != host) { return; }
        _pendingPopupHeightHistory = null;
        pending.Showing.Popup.EndToolboxGrowth(pending.Request, keep: false);
    }

    private (MenuEdit Edit, MenuItem Row, int Index, Rectangle Bounds) ReadOpenPopupReplay(PopupMenuHeightHistory height, bool forward)
    {
        var position = height.Position;
        if (position.Owner is not Menu menu || position.Child is not MenuItem row || !HasStockPopupRows(menu) ||
            row.IsDisposingOrDisposed || row.GetType() != typeof(MenuItem) || !row.Visible || row.Text != _toolboxMenuItemCaption ||
            row.Submenu is not null || row.ToolTip is not null || row.ContextMenu is not null)
        {
            throw new InvalidOperationException(_popupHeightRefusal);
        }
        VerifyContentForReplay(position, forward ? position.Without : position.With);
        var collection = new MenuCollection(menu, _menuControls, menu.Controls);
        var edit = CaptureMenuEdit(collection, trackSelection: false);
        var (bounds, desired) = forward ? menu.ReadToolboxRow(row) : menu.ReadToolboxRow(null, row);
        if (menu.DesiredSize != (forward ? height.Before : height.After) || desired != (forward ? height.After : height.Before))
        {
            throw new InvalidOperationException(_popupHeightRefusal);
        }

        int index = forward ? MenuReinsertionIndex(collection, position) : Array.IndexOf(edit.Live, row);
        if (forward)
        {
            _ = VerifyMenuCandidate(collection, row);
            if (index != edit.Live.Length) { throw new InvalidOperationException(_popupHeightRefusal); }
        }
        else if (index < 0) { throw new InvalidOperationException(_popupHeightRefusal); }
        return (edit, row, index, bounds);
    }

    private void ReplayOpenPopupHeight(PendingPopupHeightHistory pending)
    {
        var (edit, row, index, bounds) = ReadOpenPopupReplay(pending.Height, pending.Forward);
        var menu = pending.Showing.Menu;
        var host = pending.Showing.Host;
        var rows = edit.Live.Where(peer => peer != row).ToArray();
        var peers = rows.Select(static peer => peer.PhysicalBounds).ToArray();
        var revision = row.ParentRevision;
        List<DesignDeclaration> declarations = [];
        ReadOwnedReplacementDeclarations(row, MenuItem.DesignInfo, declarations);
        try
        {
            if (pending.Forward) { menu.Controls.Insert(index, row); }
            else { menu.Controls.RemoveAt(index); }
            host.Frame.SettleCurrentLayout(host.Root);
            if (pending.Forward) { VerifyMenuInsertion(edit, row, index, revision); }
            else { VerifyMenuEdit(edit, rows, row); }
            VerifyReplayedPopupHeight(pending, row, bounds, rows, peers);
            if (row.Submenu is not null || row.ContextMenu is not null || row.ToolTip is not null ||
                !MatchesToolboxDeclarations(row, MenuItem.DesignInfo, declarations))
            {
                throw new InvalidOperationException(_popupHeightRefusal);
            }
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            RollBackPopupHeightRow(menu, row, index, revision, pending.Forward, declarations);
            throw;
        }
        var position = pending.Height.Position;
        _document.RecordContent(menu, _menuControls, pending.Forward ? position.With : position.Without);
        _document.Include([row], include: pending.Forward);
        RefreshTree();
        Select(pending.Forward ? row : menu);
    }

    private void VerifyReplayedPopupHeight(PendingPopupHeightHistory pending, MenuItem row, Rectangle bounds,
        Control[] rows, Rectangle[] peers)
    {
        if (!IsCurrentPopupHistory(pending) ||
            pending.Showing.Popup.ReadToolboxGrowth(pending.Request) != Popup.ToolboxGrowthState.Confirmed ||
            pending.Showing.Menu.DesiredSize != (pending.Forward ? pending.Height.After : pending.Height.Before) ||
            !rows.Select(static peer => peer.PhysicalBounds).SequenceEqual(peers) ||
            (pending.Forward ? WindowFrame.ClipOf(row) != bounds : row.Parent is not null || row.IsDisposingOrDisposed))
        {
            throw new InvalidOperationException(_popupHeightRefusal);
        }
    }

    private static void RollBackPopupHeightRow(Menu menu, MenuItem row, int index, int revision, bool forward,
        List<DesignDeclaration> declarations)
    {
        if (menu.IsDisposingOrDisposed || row.IsDisposingOrDisposed || row.ParentRevision != revision + 1 ||
            row.LogicalToolTipOwner is not null || row.Submenu is not null || row.ContextMenu is not null || row.ToolTip is not null ||
            !MatchesToolboxDeclarations(row, MenuItem.DesignInfo, declarations)) { return; }
        if (forward && row.Parent == menu) { _ = menu.Controls.Remove(row); }
        else if (!forward && row.Parent is null) { menu.Controls.Insert(Math.Min(index, menu.Controls.Count), row); }
    }

    private sealed record PopupMenuHeightHistory(OwnedPosition Position, SizeF Before, SizeF After);
    private sealed record PendingPopupHeightHistory(Stack<EditOperation> From, Stack<EditOperation> To, EditOperation Entry, bool Forward,
        PopupMenuHeightHistory Height, DesignMenuShowing Showing, Popup.ToolboxGrowth Request);
}
