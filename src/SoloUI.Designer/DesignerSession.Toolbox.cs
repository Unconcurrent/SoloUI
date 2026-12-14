using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _retiredObjectMessage = "The authored object has left the original window.";

    private StackPanel BuildStructureCommands()
    {
        var delete = new Button { Text = "Delete", Style = ButtonStyle.Ghost };
        var duplicate = new Button { Text = "Duplicate", Style = ButtonStyle.Ghost };
        delete.Click += (_, _) => RunInspectorAction(DeleteDocumentSelection);
        duplicate.Click += (_, _) => RunInspectorAction(DuplicateSelection);
        _companion.Shortcuts.Add(new Shortcut(Key.Delete, KeyModifiers.None), (_, _) => DeleteDocumentSelection());
        _companion.Shortcuts.Add(new Shortcut(Key.C, KeyModifiers.Primary), (_, _) => CopySelection(cut: false));
        _companion.Shortcuts.Add(new Shortcut(Key.X, KeyModifiers.Primary), (_, _) => CopySelection(cut: true));
        _companion.Shortcuts.Add(new Shortcut(Key.V, KeyModifiers.Primary), (_, _) => PasteSelection());
        _ownedChildEarlier.Click += (_, _) => RunInspectorAction(() => MoveSelectedOwnedChild(-1));
        _ownedChildLater.Click += (_, _) => RunInspectorAction(() => MoveSelectedOwnedChild(1));
        _replaceOwnedContent.Click += (_, _) => RunInspectorAction(ReplaceOwnedContent);
        BuildSplitContentChoices();
        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Controls = [delete, duplicate, _replaceOwnedContent, _replaceSplitContent],
        };
        _ownedChildActions.Controls.Add(_ownedChildEarlier);
        _ownedChildActions.Controls.Add(_ownedChildLater);
        return new StackPanel { Dock = Edges.Top, Controls = [commands, _ownedChildActions] };
    }

    private bool PlaceAt(Control hit, PointF point, bool keyboard = false)
    {
        if (_placing is null || _placementCard is not { } card || _surface is not { } surface)
        {
            return false;
        }
        var groupBox = _armedToolboxGroupBox;
        using var registered = _armedRegisteredStack;
        _armedRegisteredStack = null;
        using var visual = _armedToolboxVisual;
        _armedToolboxVisual = null;
        ClearArmedToolboxVisual();
        _placing = null;
        _placementCard = null;
        UpdateToolboxCursors(null);
        ClearSemanticToolboxCue();
        _status.Text = string.Empty;
        if (keyboard && ReferenceEquals(card.Entry.Table, ContextMenu.DesignInfo))
        {
            _ = PlaceToolboxContextMenu(card.Entry.Table, ReadContextMenuTarget(hit));
        }
        else if (keyboard && UsesEmptyPopupCard(card.Entry))
        {
            _ = TryPlaceWindowPopup(card.Entry.Table, hit);
        }
        else if (keyboard && UsesStockBarPart(card.Entry))
        {
            PlaceBarPartFromSelection(card.Entry, hit);
        }
        else if (IsSemanticToolboxEntry(card.Entry))
        {
            _ = PlaceSemanticToolboxTarget(card, surface, hit, point, () => CanUseSpecimen(card));
        }
        else if (ReadRegisteredStack(card, hit) is { } stack) { _ = PlaceRegisteredStackButton(card, stack, registered); }
        else { _ = PlaceProjectedToolboxControl(card, hit, point, visual, useHotspot: false, groupBox); }
        if (IsActive) { _toolboxStatus.Text = _status.Text; }
        return true;
    }

    private bool PlaceTypeAt(DesignTable table, Control hit, PointF point, Action<Control>? prepare = null)
    {
        if (!IsActive) { return false; }
        if (ReferenceEquals(table, ContextMenu.DesignInfo))
        {
            return PlaceToolboxContextMenu(table, ReadContextMenuTarget(hit));
        }
        if (TryPlaceSubmenuAt(table, hit) is bool submenuPlaced) { return submenuPlaced; }
        if (TryPlaceWindowPopup(table, hit) is bool popupPlaced) { return popupPlaced; }
        if (TryPlaceTitleBarContent(table, hit) is bool captionPlaced) { return captionPlaced; }
        if (FindVacantTabBody(hit, table) is { } page)
        {
            return TryReplaceOwnedContent(ReadOwnedContent(page, _tabContentSlot), table, _ownedContentSelectionRevision);
        }
        var windowPlacement = ReadWindowPlacement();
        if (table.CreateInstance() is not Control child) { return false; }
        if (child is BarChart barChart) { barChart.Bars = SampleBars(); }
        prepare?.Invoke(child);
        if (ReadToolboxPlacementSite(hit, child.GetType()) is { } site)
        {
            var (owner, member) = site;
            if (ReferenceEquals(member, _windowControls)) { return PlaceWindowChild(windowPlacement, child, table, point); }
            if (owner is Panel)
            {
                RectangleF bounds = SelectionOverlay.WindowBounds(owner);
                child.Location = new(point.X - bounds.X - owner.Padding.Left, point.Y - bounds.Y - owner.Padding.Top);
            }
            return PlaceInstance(owner, member, child, table);
        }
        child.Dispose();
        _status.Text = "Choose an authored container that accepts this control.";
        return false;
    }

    private void PlaceModel(DesignCatalog.ToolboxEntry entry)
    {
        for (var owner = _selected; owner is not null; owner = FindOwner(owner)?.Owner)
        {
            if (_document.IsIncluded(owner) &&
                FirstVacantContent(owner, _document.Find(owner)?.Table, entry.Type) is { } member &&
                IsToolboxModelMember(entry, member))
            {
                PlaceModel(entry, owner, member);
                return;
            }
        }
        _status.Text = "Select an authored container that accepts this item.";
    }

    private bool PlaceInstance(object owner, DesignMember member, object child, DesignTable table)
    {
        int? previousParentRevision = (child as Control)?.ParentRevision;
        var location = TryInsert(owner, member, child, out var failure);
        if (location is null)
        {
            if (child is Control control) { DisposeUnadopted(control, member, previousParentRevision); }
            if (IsActive) { _status.Text = failure?.Message ?? "The destination did not retain the item."; }
            return false;
        }

        PublishPlacedInstance(location, child, table);
        if (failure is not null) { _status.Text = failure.Message; }
        return true;
    }

    private void PublishPlacedInstance(OwnedPosition location, object child, DesignTable table, PopupMenuHeightHistory? popupHeight = null)
    {
        _document.Add(child, table);
        RecordDeclaredValues(child, table);
        RecordInitialContent(child, table);
        FinishInsertion(location, [child], popupHeight);
    }

    private void RecordInitialContent(object owner, DesignTable table)
    {
        foreach (var relation in ReadInitialContent(owner, table))
        {
            _document.RestoreContent(owner, relation.Member, relation);
        }
    }

    private static IEnumerable<DesignContentRelation> ReadInitialContent(object owner, DesignTable table)
    {
        for (DesignTable? current = table; current is not null; current = current.BaseTable)
        {
            foreach (var member in current.Members)
            {
                if (member is IDesignContent { Kind: DesignContentKind.Slot or DesignContentKind.Reference } content)
                {
                    yield return new(owner, member, content.Read(owner));
                }
            }
        }
    }

    private OwnedPosition? TryInsert(object owner, DesignMember member, object child, out Exception? failure, int? liveIndex = null,
        MenuEdit? menuEdit = null)
    {
        if (MenuCollectionOf(owner, member) is { } menu) { return TryInsertMenuChild(menu, child, liveIndex, menuEdit, out failure); }
        if (ReadTreeCollectionOwner(owner, member) is { } treeOwner && child is TreeNode node)
        {
            return TryInsertTreeNode(treeOwner, node, liveIndex, out failure);
        }
        failure = null;
        if (!IsActive || !IsLiveAuthoringOwner(owner))
        {
            failure = new InvalidOperationException("The authored destination has left the original window.");
            return null;
        }
        if (ContainsAuthoredChild(owner, member, child))
        {
            failure = new InvalidOperationException("The destination already contains this item.");
            return null;
        }
        if (IsGuardedContentSlot(member) && owner is Control container && child is Control content)
        {
            return TryInsertOwnedContent(container, member, content, out failure);
        }
        var tabAdmission = AdmitTabStructure(owner, member, child);
        var toolTipAdmission = ReadToolTipEdge(owner, member);
        var childAdmission = ReadOwnedChildStructure(owner, member, child);
        var tableAdmission = ReadTableColumnChange(owner, member, child);
        try
        {
            VerifyToolTipStart(toolTipAdmission);
            VerifyOwnedChildStart(childAdmission);
            VerifyTableColumnStart(tableAdmission);
            InsertChild(owner, member, child, liveIndex);
            VerifyTableColumnResult(tableAdmission, inserting: true);
            VerifyTabStructureResult(tabAdmission, inserting: true);
            VerifyToolTipResult(toolTipAdmission, child as Control);
            VerifyOwnedChildResult(childAdmission, inserting: true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            failure = error;
            if (tabAdmission.HasValue || toolTipAdmission.HasValue || childAdmission.HasValue || tableAdmission.HasValue) { return null; }
        }

        if (!IsActive || !IsLiveAuthoringOwner(owner))
        {
            return null;
        }
        if (member is IDesignItems items)
        {
            return ReadInsertedPosition(owner, member, child, items, childAdmission?.Lifetime,
                tableAdmission?.Owner, tabAdmission?.ViewAttachment);
        }
        return member is IDesignContent slot && ReferenceEquals(slot.Read(owner), child)
            ? new(owner, member, null, child, child, -1, toolTipAdmission?.Attachment, childAdmission?.Lifetime) : null;
    }

    private void VerifyAuthoringOwner(object owner, DesignMember? member = null)
    {
        if (!IsActive || !IsLiveMemberOwner(owner, member))
        {
            throw new InvalidOperationException(_retiredObjectMessage);
        }
    }

    private bool IsLiveAuthoringOwner(object owner)
    {
        while (_document.IsIncluded(owner))
        {
            if (ReferenceEquals(owner, _original)) { return true; }
            if (owner is Control control && control.Window != _original) { return false; }
            if (FindOwner(owner) is not { } relation || !IsLivePosition(relation)) { return false; }
            owner = relation.Owner;
        }
        return false;
    }

    private static bool IsLivePosition(OwnedPosition position) => position.Member switch
    {
        IDesignItems => position.LiveIndex >= 0,
        IDesignContent slot => ReferenceEquals(slot.Read(position.Owner), position.Child),
        _ => false,
    };

    private void FinishInsertion(OwnedPosition location, object[] subtree, PopupMenuHeightHistory? popupHeight = null)
    {
        if (location.OwnedContent is { } slot)
        {
            RecordOwnedContentEdit(slot, [], (Control)location.Child, subtree);
            return;
        }
        location = TrackCollectionHistory(location, subtree);
        var saved = ReadTabStructureSelection(location);
        _document.RecordContent(location.Owner, location.Member, location.With);
        SaveTabStructureSelection(location, saved);
        RecordEdit(session => session.ReplayRemove(location, subtree, saved), session => session.ReplayReinsert(location, subtree, saved),
            popupHeight: popupHeight);
        _status.Text = string.Empty;
        RefreshTree();
        Select(location.Child);
        if (location.MenuEdges is not null) { _ = _tree.Focus(); }
    }

    private static void InsertChild(object owner, DesignMember member, object child, int? index)
    {
        if (member is IDesignItems items) { items.Insert(owner, Math.Min(index ?? items.Count(owner), items.Count(owner)), child); }
        else if (member is IDesignContent slot && slot.Read(owner) is null) { slot.Assign(owner, child); }
        else { throw new InvalidOperationException("Choose an empty authored content slot."); }
    }

    private ValueTask DeleteSingleSelection()
    {
        if (!IsActive || _selected is not { } child || child == _original || FindOwner(child) is not { } position)
        {
            return default;
        }
        if (MenuCollectionOf(position.Owner, position.Member) is { } menu) { return DeleteMenuSelection(menu, position); }
        if (ReferenceEquals(position.Member, _submenuSlot)) { return DeleteSubmenuSelection(position); }
        if (position.Member == _windowPopups && child is Popup popup) { return DeleteWindowPopup(position, popup); }
        if (!CanDeleteSelectedToolTip(position) || !CanUseOwnedChildSelection(position) ||
            !CanUseTableColumnSelection(position.TableOwner) || !CanUseTabStructure(position) ||
            !CanUseTreeNodeSelection(position.TreeOwner) ||
            !IsLiveAuthoringOwner(position.Owner) || !IsLivePosition(position))
        {
            return default;
        }

        object[] removed = OwnedSubtree(child).ToArray();
        if (HasExternalReference(removed))
        {
            _status.Text = "Clear references to this selection before deleting it.";
            return default;
        }

        if (IsGuardedContentSlot(position.Member)) { return ClearOwnedContent(position, removed); }

        position = TrackCollectionHistory(position, removed);
        var before = ReadTabStructureSelection(position);
        var after = ReferenceEquals(before, child) ? null : before;
        try { Remove(position, removed, after); }
        catch (InvalidOperationException failure) when (failure is
            TabStructureChangedException or ToolTipStructureChangedException or OwnedChildStructureChangedException)
        {
            if (IsActive)
            {
                RefreshTree();
                _status.Text = failure.Message;
            }
            return default;
        }
        RecordEdit(session => session.ReplayReinsert(position, removed, before), session => session.ReplayRemove(position, removed, after));
        Select(position.Owner);
        return default;
    }

    private void Remove(OwnedPosition position, object[] removed, TabPage? savedPage)
    {
        if (MenuCollectionOf(position.Owner, position.Member) is { } menu)
        {
            RemoveMenuChild(menu, position, removed);
            return;
        }
        if (position.TreeOwner is { } treeOwner && position.Child is TreeNode node) { RemoveTreeNode(treeOwner, node); }
        else { RemoveAuthoredStructure(position); }
        _document.RecordContent(position.Owner, position.Member, position.Without);
        _document.Include(removed, include: false);
        SaveTabStructureSelection(position, savedPage);
        RefreshTree();
        Select(position.Owner);
    }

    private void ReplayRemove(OwnedPosition position, object[] removed, TabPage? savedPage)
    {
        position = ValidateTreeReplay(position, position.With);
        VerifyContentForReplay(position, position.With);
        Remove(position, removed, savedPage);
    }

    private void ReplayReinsert(OwnedPosition position, object[] restored, TabPage? savedPage)
    {
        position = ValidateTreeReplay(position, position.Without);
        VerifyContentForReplay(position, position.Without);
        Reinsert(position, restored, savedPage);
    }

    private void VerifyContentForReplay(OwnedPosition position, object? expected)
    {
        if (MenuCollectionOf(position.Owner, position.Member) is { } menu && expected is object[] menuChildren)
        {
            VerifyMenuReplay(menu, position.MenuEdges, menuChildren);
            return;
        }
        if (position.TableOwner is { } tableOwner && expected is object[] columns)
        {
            CheckTableColumnReplay(position, tableOwner, columns);
            return;
        }
        VerifyHistoryOwner(position.Owner);
        if (position.ToolTipAttachment is int attachment)
        {
            VerifyToolTipHistory(position, attachment, expected);
            return;
        }
        if (position.ChildOwner is { } childOwner)
        {
            VerifyOwnedChildHistory(position, childOwner, expected);
            return;
        }
        if (VerifyTabStructureReplay(position, expected)) { return; }
        if (position.Member is IDesignItems items && expected is object[] children)
        {
            var live = new List<object>();
            for (int index = 0; index < items.Count(position.Owner); index++)
            {
                if (items.ReadAt(position.Owner, index) is { } child && _document.IsIncluded(child)) { live.Add(child); }
            }
            if (live.SequenceEqual(children, ReferenceEqualityComparer.Instance)) { return; }
        }
        else if (position.Member is IDesignContent slot && ReferenceEquals(slot.Read(position.Owner), expected))
        {
            return;
        }
        throw new StaleHistoryException("The authored contents changed outside the designer.");
    }

    private void Reinsert(OwnedPosition position, object[] restored, TabPage? savedPage)
    {
        var menu = MenuCollectionOf(position.Owner, position.Member);
        int? index = menu is not null
            ? MenuReinsertionIndex(menu, position)
            : position.TableOwner is { } tableOwner
                ? TableColumnReinsertionIndex(position, tableOwner.Table)
                : position.TreeOwner is { } treeOwner
                    ? TreeReinsertionIndex(position, treeOwner) : RestoreInsertionIndex(position);
        var menuEdit = menu is null ? null : CaptureMenuEdit(menu, trackSelection: false);
        var committed = position.GridCellSlot.HasValue ? ReinsertToolboxGridCell(position, index, out var failure)
            : TryInsert(position.Owner, position.Member, position.Child, out failure, index, menuEdit);
        if (committed is null)
        {
            throw new InvalidOperationException(failure?.Message ?? "The destination did not retain the item.", failure);
        }
        object? authored = IsTabStructure(position) || position.ChildOwner.HasValue || position.TableOwner.HasValue ||
            position.TreeOwner.HasValue
            ? position.With : committed.With;
        _document.RecordContent(position.Owner, position.Member, authored);
        _document.Include(restored, include: true);
        RememberReinsertedCollection(position);
        SaveTabStructureSelection(position, savedPage);
        _status.Text = failure?.Message ?? string.Empty;
        RefreshTree();
        Select(position.Child);
        if (position.MenuEdges is not null) { _ = _tree.Focus(); }
    }

    private OwnedPosition? FindOwner(object child)
    {
        foreach (var relation in _document.Content)
        {
            if (!_document.IsIncluded(relation.Instance))
            {
                continue;
            }
            if (relation.Member is IDesignItems items && relation.Value is IEnumerable<object> children &&
                children.Any(value => ReferenceEquals(value, child)))
            {
                return new(relation.Instance, relation.Member, children.Where(value => !ReferenceEquals(value, child)).ToArray(),
                    children.ToArray(), child, LiveIndex(relation.Instance, items, child),
                    ChildOwner: ReadOwnedChildLifetime(relation.Instance, relation.Member),
                    TableOwner: ReadTableColumnOwner(relation.Instance, relation.Member),
                    TabAttachment: ReadTabStructureAttachment(relation.Instance, relation.Member),
                    TreeOwner: ReadTreeCollectionOwner(relation.Instance, relation.Member));
            }
            if (relation.Member is IDesignContent { Kind: DesignContentKind.Slot } && ReferenceEquals(relation.Value, child))
            {
                return new(relation.Instance, relation.Member, null, child, child, -1,
                    ReferenceEquals(relation.Member, _toolTipSlot) && relation.Instance is Control owner ? owner.Attachment : null,
                    ReadOwnedChildLifetime(relation.Instance, relation.Member));
            }
        }
        return null;
    }

    private object[] DeclaredChildren(object owner, DesignMember member) =>
        _document.Relationship(owner, member)?.Value is IEnumerable<object> children ? children.ToArray() : [];

    private void RecordDeclaredValues(object instance, DesignTable? table)
    {
        for (; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is IDesignValue entry) { _document.Record(instance, member, entry); }
            }
        }
    }

    private static DesignMember? FirstVacantContent(object owner, DesignTable? table, Type childType, bool forPlacement = false)
    {
        for (; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                // A tooltip is edited through its slot. The owner's ordinary surface describes layout placement.
                if (forPlacement && ReferenceEquals(member, _toolTipSlot)) { continue; }
                if (member is IDesignContent content && content.ValueType.IsAssignableFrom(childType) &&
                    (content is IDesignItems || content.Kind == DesignContentKind.Slot && content.Read(owner) is null))
                {
                    return member;
                }
            }
        }
        return null;
    }

    private sealed record OwnedPosition(object Owner, DesignMember Member, object? Without, object? With, object Child, int LiveIndex,
        int? ToolTipAttachment = null, OwnedChildLifetime? ChildOwner = null, OwnedContentBasis? OwnedContent = null,
        MenuValueEdge[]? MenuEdges = null, TableColumnOwner? TableOwner = null, ColumnHistoryMembership? ColumnMembership = null,
        int? TabAttachment = null, TabHistoryMembership? TabMembership = null,
        TreeCollectionOwner? TreeOwner = null, TreeCollectionHistory? TreeHistory = null,
        WindowChildMembership? WindowMembership = null, TableToolboxPlacement? ColumnPlacement = null,
        GridToolboxSlot? GridCellSlot = null);
}
