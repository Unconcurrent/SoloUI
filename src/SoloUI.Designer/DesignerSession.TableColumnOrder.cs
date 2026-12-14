using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _tableColumns = TableView.DesignInfo.Members.Single(
        member => member.Name == nameof(TableView.Columns));

    private SelectedTableColumn? _selectedTableColumn;
    private readonly Dictionary<TableColumn, ColumnHistoryMembership> _columnMemberships = new();

    private static TableColumnOwner? ReadTableColumnOwner(object owner, DesignMember member) =>
        ReferenceEquals(member, _tableColumns) && owner is TableView table
            ? new(table, table.Attachment) : null;

    private bool IsCurrentTableColumnOwner(TableColumnOwner owner) =>
        IsActive && !_showing.IsRetiring && owner.Table.Attachment == owner.Attachment && IsLiveAuthoringOwner(owner.Table);

    private bool TableColumnOrderMatches(TableColumnOwner owner, object[] expected) =>
        DeclaredChildren(owner.Table, _tableColumns).SequenceEqual(expected, ReferenceEqualityComparer.Instance) &&
        LiveAuthoredColumnsMatch(owner.Table, expected);

    private bool LiveAuthoredColumnsMatch(TableView table, object[] expected) =>
        table.Columns.Where(_document.IsIncluded).SequenceEqual(expected, ReferenceEqualityComparer.Instance);

    private bool UpdateTableColumnSelection(object selected)
    {
        _selectedTableColumn = null;
        if (selected is TableView table)
        {
            _selectedTableColumn = new(new(table, table.Attachment), selected, 0);
            _ownedChildActions.Visible = false;
            return true;
        }
        if (selected is not TableColumn column || FindOwner(column) is not { TableOwner: { } owner, With: object[] order })
        {
            return false;
        }

        _selectedTableColumn = new(owner, column, column.Membership);
        _ownedChildActions.Visible = true;
        _ownedChildEarlier.Name = "MoveTableColumnEarlier";
        _ownedChildLater.Name = "MoveTableColumnLater";
        int index = Array.FindIndex(order, item => ReferenceEquals(item, column));
        bool current = IsCurrentTableColumnSelection(owner) && TableColumnOrderMatches(owner, order);
        _ownedChildEarlier.Enabled = current && index > 0;
        _ownedChildLater.Enabled = current && index >= 0 && index + 1 < order.Length;
        return true;
    }

    private bool IsCurrentTableColumnSelection(TableColumnOwner owner) =>
        _selectedTableColumn is { } selection && selection.Owner == owner && IsCurrentTableColumnOwner(owner) &&
        ReferenceEquals(_selected, selection.Item) && (selection.Item is not TableColumn column ||
            column.Table == owner.Table && column.Membership == selection.Membership);

    private bool CanUseTableColumnSelection(TableColumnOwner? owner)
    {
        if (owner is null || IsCurrentTableColumnSelection(owner.Value)) { return true; }
        _status.Text = "The table changed. Select its current column before editing.";
        return false;
    }

    private ValueTask MoveSelectedTableColumn(TableColumn column, int direction)
    {
        if (FindOwner(column) is not { TableOwner: { } owner, With: object[] before } ||
            !CanUseTableColumnSelection(owner))
        {
            return default;
        }

        int from = Array.FindIndex(before, item => ReferenceEquals(item, column));
        int to = from + direction;
        if (from < 0 || (uint)to >= (uint)before.Length) { return default; }

        var neighbor = (TableColumn)before[to];
        var move = new TableColumnMove(owner, CaptureColumnHistoryMembership(column), CaptureColumnHistoryMembership(neighbor));
        var after = (object[])before.Clone();
        (after[from], after[to]) = (after[to], after[from]);
        try
        {
            PublishTableColumnMove(move, before, after);
            RecordEdit(session => session.PublishTableColumnMove(move, after, before),
                session => session.PublishTableColumnMove(move, before, after));
        }
        catch (InvalidOperationException failure)
        {
            if (IsActive) { _status.Text = failure.Message; }
        }
        return default;
    }

    private void PublishTableColumnMove(TableColumnMove move, object[] expected, object[] desired)
    {
        var table = move.Owner.Table;
        CheckTableColumnHistory(move.Owner, expected);
        if (!IsCurrentColumnMembership(move.Column) || !IsCurrentColumnMembership(move.Neighbor))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }

        int revision = unchecked(table.ColumnStructure + 1);
        bool moved;
        try { moved = table.SwapAttachedColumns(move.Column.Column, move.Neighbor.Column); }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw new OwnedChildStructureChangedException(failure);
        }

        if (!moved || !IsCurrentTableColumnOwner(move.Owner) ||
            table.ColumnStructure != revision ||
            !DeclaredChildren(table, _tableColumns).SequenceEqual(expected, ReferenceEqualityComparer.Instance) ||
            !LiveAuthoredColumnsMatch(table, desired))
        {
            throw new OwnedChildStructureChangedException();
        }
        _document.RecordContent(table, _tableColumns, desired);
        _status.Text = string.Empty;
        RefreshTree();
        Select(move.Column.Column);
    }

    private ColumnHistoryMembership CaptureColumnHistoryMembership(TableColumn column)
    {
        if (!_columnMemberships.TryGetValue(column, out var lifetime) || !IsCurrentColumnMembership(lifetime))
        {
            lifetime = new(column);
            _columnMemberships[column] = lifetime;
        }
        return lifetime;
    }

    private bool IsCurrentColumnMembership(ColumnHistoryMembership lifetime) =>
        _columnMemberships.TryGetValue(lifetime.Column, out var current) &&
        current == lifetime && lifetime.Column.Membership == lifetime.Membership;

    private OwnedPosition TrackColumnHistory(OwnedPosition position) =>
        position.TableOwner.HasValue && position.Child is TableColumn column
            ? position with { ColumnMembership = CaptureColumnHistoryMembership(column) }
            : position;

    private void RememberReinsertedColumn(OwnedPosition position)
    {
        if (position.ColumnMembership is { } lifetime)
        {
            lifetime.Membership = lifetime.Column.Membership;
            _columnMemberships[lifetime.Column] = lifetime;
        }
    }

    private void CheckTableColumnReplay(OwnedPosition position, TableColumnOwner owner, object[] expected)
    {
        CheckTableColumnHistory(owner, expected);
        if (ReferenceEquals(expected, position.With) &&
            position.ColumnMembership is { } lifetime && !IsCurrentColumnMembership(lifetime))
        {
            throw new StaleHistoryException(_retiredObjectMessage);
        }
    }

    private TableColumnDestination? CaptureTableColumnDestination(object owner, DesignMember member)
    {
        if (ReadTableColumnOwner(owner, member) is not { } lifetime) { return null; }
        if (!IsCurrentTableColumnSelection(lifetime) || _selectedTableColumn is not { } selection)
        {
            throw new OwnedChildStructureChangedException();
        }
        return new(selection, lifetime.Table.ColumnStructure, _document.Relationship(owner, member));
    }

    private void VerifyTableColumnDestination(TableColumnDestination? basis, bool inserted = false)
    {
        if (basis is not { } current) { return; }
        var owner = current.Selection.Owner;
        int revision = unchecked(current.Revision + (inserted ? 1 : 0));
        if (!ReferenceEquals(_selectedTableColumn, current.Selection) || !IsCurrentTableColumnSelection(owner) ||
            owner.Table.ColumnStructure != revision || _document.Relationship(owner.Table, _tableColumns) != current.Saved)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private TableColumnChange? ReadTableColumnChange(object owner, DesignMember member, object child) =>
        ReadTableColumnOwner(owner, member) is { } lifetime && child is TableColumn column
            ? new(lifetime, column, column.Membership, lifetime.Table.ColumnStructure, _document.Relationship(owner, member))
            : null;

    private void VerifyTableColumnStart(TableColumnChange? change)
    {
        if (change is not { } current) { return; }
        var expected = DeclaredChildren(current.Owner.Table, _tableColumns);
        if (!IsCurrentTableColumnOwner(current.Owner) || !TableColumnOrderMatches(current.Owner, expected))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void VerifyTableColumnResult(TableColumnChange? change, bool inserting)
    {
        if (change is not { } current) { return; }
        if (!IsCurrentTableColumnOwner(current.Owner) ||
            current.Owner.Table.ColumnStructure != unchecked(current.Revision + 1) ||
            current.Column.Membership != unchecked(current.Membership + 1) ||
            current.Column.Table != (inserting ? current.Owner.Table : null) ||
            _document.Relationship(current.Owner.Table, _tableColumns) != current.Saved)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void CheckTableColumnHistory(TableColumnOwner owner, object[] expected)
    {
        if (!IsCurrentTableColumnOwner(owner)) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (!TableColumnOrderMatches(owner, expected))
        {
            throw new StaleHistoryException("The authored columns changed outside the designer.");
        }
    }

    private static int TableColumnReinsertionIndex(OwnedPosition position, TableView table)
    {
        var member = (IDesignItems)_tableColumns;
        if (position.ColumnPlacement is { } placement)
        {
            if (placement.Anchor is null) { return table.Columns.Count; }
            int anchor = LiveIndex(table, member, placement.Anchor);
            if (anchor < 0) { throw new StaleHistoryException("The authored column boundary changed."); }
            return placement.After ? anchor + 1 : anchor;
        }
        var order = (object[])position.With!;
        int index = Array.FindIndex(order, entry => ReferenceEquals(entry, position.Child));
        if (index < 0) { throw new StaleHistoryException("The authored column order changed."); }
        if (index + 1 < order.Length) { return LiveIndex(table, member, order[index + 1]); }
        if (index > 0) { return LiveIndex(table, member, order[index - 1]) + 1; }
        return table.Columns.Count;
    }

    private readonly record struct TableColumnOwner(TableView Table, int Attachment);
    private sealed record SelectedTableColumn(TableColumnOwner Owner, object Item, int Membership);
    private readonly record struct TableColumnMove(
        TableColumnOwner Owner, ColumnHistoryMembership Column, ColumnHistoryMembership Neighbor);

    private sealed class ColumnHistoryMembership(TableColumn column)
    {
        public TableColumn Column { get; } = column;
        public int Membership { get; set; } = column.Membership;
    }

    private readonly record struct TableColumnDestination(SelectedTableColumn Selection, int Revision, DesignContentRelation? Saved);
    private readonly record struct TableColumnChange(TableColumnOwner Owner, TableColumn Column, int Membership,
        int Revision, DesignContentRelation? Saved);
}
