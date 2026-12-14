using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _contextMenuFitRefusal = "Choose a visible control with room to show the empty context menu.";

    private bool PlacePointerContextMenu(DesignCatalog.ToolboxEntry entry, DesignSurface surface, Control hit, PointF point,
        Func<bool> isCurrent)
    {
        var site = ReadContextMenuPlacementTarget(entry, hit);
        if (site is null && UsesEmptyContextMenuCard(entry) && ReadContextMenuTarget(hit) is not null)
        {
            _status.Text = _contextMenuFitRefusal;
            return false;
        }
        return PlaceToolboxContextMenu(entry.Table, site?.Owner as Control, () =>
            isCurrent() && surface.HitTest(point) is { } current && ReadContextMenuPlacementTarget(entry, current) == site);
    }

    private bool UsesEmptyContextMenuCard(DesignCatalog.ToolboxEntry entry) =>
        ReferenceEquals(entry.Table, ContextMenu.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null;

    private string DescribeContextMenuPlacement(Control hit, SemanticToolboxTarget? target) =>
        target is not null ? "Assign an empty context menu." :
            ReadContextMenuTarget(hit) is not null ? _contextMenuFitRefusal :
                "Choose an authored control with a vacant ContextMenu reference.";

    private SemanticToolboxTarget? ReadContextMenuPlacementTarget(DesignCatalog.ToolboxEntry entry, Control hit)
    {
        if (ReadContextMenuTarget(hit) is not { } owner) { return null; }
        if (!UsesEmptyContextMenuCard(entry))
        {
            return new(owner, _contextMenuMember, null, owner.Attachment, 0, 0, SelectionOverlay.WindowBounds(owner));
        }
        if (ReadEmptyToolboxCard(owner) is not { } cue) { return null; }
        return new(owner, _contextMenuMember, null, owner.Attachment, unchecked((int)owner.ContextMenuRevision), 0,
            cue.LogicalCard, ContextMenuCue: cue);
    }

    private ContextMenuToolboxCue? ReadEmptyToolboxCard(Control owner, string? title = null, string? emptyText = null,
        PointF? point = null)
        => ReadEmptyToolboxCard(_showing, owner, title, emptyText, point);

    private static ContextMenuToolboxCue? ReadEmptyToolboxCard(WindowHost host, Control owner, string? title,
        string? emptyText = null, PointF? point = null)
    {
        var surface = host.Root;
        if (owner.Surface != surface || surface.TextRenderer is not { } renderer) { return null; }
        for (Control? current = owner; current is not null; current = current.Parent)
        {
            if (current.IsMeasureDirty || current.IsLayoutDirty) { return null; }
        }
        var canvas = new Rectangle(Point.Empty, host.Configuration.PixelSize);
        if (host.Window is { } window)
        {
            canvas.Intersect(window.ProjectChildDeviceBounds(window.ClientContentBounds));
        }
        var anchor = point is { } p
            ? new Rectangle(LayoutRounding.PhysicalEdge(p.X, surface.Scale), LayoutRounding.PhysicalEdge(p.Y, surface.Scale), 1, 1)
            : WindowFrame.ClipOf(owner);
        var size = ContextMenuToolboxCard.Measure(renderer, surface.EffectiveTheme, title, emptyText);
        var cue = ContextMenuToolboxCue.Fit(anchor, canvas, size, surface.Scale);
        return cue is { } fitted ? fitted with { Title = title, EmptyText = emptyText } : null;
    }

    private Control? ReadContextMenuTarget(Control hit)
    {
        for (Control? owner = hit; owner is not null; owner = owner.Parent)
        {
            if (!_document.IsIncluded(owner)) { continue; }
            return owner is not (Window or Panel) && IsCurrentContextMenuOwner(owner, owner.Attachment) &&
                owner.ContextMenu is null && _document.Relationship(owner, _contextMenuMember)?.Value is null ? owner : null;
        }
        return null;
    }

    private bool PlaceToolboxContextMenu(DesignTable table, Control? owner, Func<bool>? currentTarget = null)
    {
        if (owner is null)
        {
            _status.Text = "Choose an authored control with a vacant ContextMenu reference. Use the reference editor to replace a menu.";
            return false;
        }

        var before = ReadContextMenu(owner);
        int attachment = owner.Attachment;
        uint revision = owner.ContextMenuRevision;
        var entry = (IDesignContent)_contextMenuMember;
        try
        {
            VerifyFreshContextMenuTarget(owner, attachment, revision, before, currentTarget);
            if (table.CreateInstance() is not ContextMenu menu || menu.Attachment != 0 || menu.ParentRevision != 0)
            {
                throw new InvalidOperationException("The factory must return a fresh context menu.");
            }
            VerifyNewContextMenu(menu, table, null);
            VerifyFreshContextMenuTarget(owner, attachment, revision, before, currentTarget);

            entry.Assign(owner, menu);
            VerifyPlacedContextMenu(owner, attachment, unchecked(revision + 1), menu, before.Recorded);
            VerifyNewContextMenu(menu, table, owner);
            VerifyPlacedContextMenu(owner, attachment, unchecked(revision + 1), menu, before.Recorded);

            var after = new ContextMenuState(menu, new(owner, _contextMenuMember, menu));
            _document.Add(menu, table);
            RecordDeclaredValues(menu, table);
            RecordInitialContent(menu, table);
            _document.RestoreContent(owner, _contextMenuMember, after.Recorded);
            RecordEdit(session => session.ReplayToolboxContextMenu(owner, attachment, menu, table, after, before, include: false),
                session => session.ReplayToolboxContextMenu(owner, attachment, menu, table, before, after, include: true));
            _status.Text = string.Empty;
            RefreshTree();
            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            if (IsActive) { _status.Text = failure.Message; }
            return false;
        }
    }

    private void VerifyFreshContextMenuTarget(Control owner, int attachment, uint revision, ContextMenuState before,
        Func<bool>? currentTarget)
    {
        if (!IsActive || !IsCurrentContextMenuOwner(owner, attachment) || owner.ContextMenuRevision != revision ||
            !SameContextMenuState(ReadContextMenu(owner), before) || currentTarget?.Invoke() == false)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void VerifyPlacedContextMenu(Control owner, int attachment, uint revision, ContextMenu? expected,
        DesignContentRelation? saved)
    {
        if (!IsActive || !IsCurrentContextMenuOwner(owner, attachment) || owner.ContextMenuRevision != revision ||
            !ReferenceEquals(owner.ContextMenu, expected) || _document.Relationship(owner, _contextMenuMember) != saved)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void VerifyNewContextMenu(ContextMenu menu, DesignTable table, Control? owner)
    {
        if (!CanUseContextMenu(menu, requireSource: false) || menu.HasOtherReference(owner) ||
            _document.Find(menu) is not null || _catalog.TryExternalResource(menu, out _))
        {
            throw new InvalidOperationException("The factory must return a private, detached context menu.");
        }
        VerifyToolboxFactory(table, menu);
    }

    private void ReplayToolboxContextMenu(Control owner, int attachment, ContextMenu menu, DesignTable table,
        ContextMenuState expected, ContextMenuState next, bool include)
    {
        VerifyHistoryOwner(owner);
        if (!IsCurrentContextMenuOwner(owner, attachment) || menu.IsDisposingOrDisposed ||
            !SameContextMenuState(ReadContextMenu(owner), expected))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }

        uint revision = owner.ContextMenuRevision;
        VerifyToolboxContextMenuReplay(owner, menu, table);
        ((IDesignContent)_contextMenuMember).Assign(owner, next.Live);
        VerifyPlacedContextMenu(owner, attachment, unchecked(revision + 1), next.Live, expected.Recorded);
        VerifyToolboxContextMenuReplay(owner, menu, table);
        VerifyPlacedContextMenu(owner, attachment, unchecked(revision + 1), next.Live, expected.Recorded);
        _document.Include([menu], include);
        _document.RestoreContent(owner, _contextMenuMember, next.Recorded);
        QueueMenuContextRefresh();
    }

    private void VerifyToolboxContextMenuReplay(Control owner, ContextMenu menu, DesignTable table)
    {
        if (menu.Parent is not null || menu.ShowingPopup is not null || menu.HasOtherReference(owner) ||
            _document.Content.Any(relation => _document.IsIncluded(relation.Instance) &&
                !ReferenceEquals(relation.Instance, owner) &&
                (ReferenceEquals(relation.Value, menu) || IsContextMenuOwner(relation, menu))))
        {
            throw new InvalidOperationException("The context menu is in use elsewhere. Release it before retrying.");
        }
        VerifyToolboxFactory(table, menu);
    }
}
