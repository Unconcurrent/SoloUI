namespace SoloUI.Controls;

/// <content>Attached column placement and positional sort admission.</content>
public partial class TableView
{
    private SortRequest? _positionalSort;
    private int _completedSortPosition = -1;

    internal int ColumnStructure => _columnStructure;

    internal bool SwapAttachedColumns(TableColumn column, TableColumn neighbor)
    {
        VerifyMutable();
        int from = _columns.IndexOf(column);
        int to = _columns.IndexOf(neighbor);
        if (from < 0 || to < 0 || from == to) { return false; }

        if (_edit is { Draft: null } edit && (edit.Column == column || edit.Column == neighbor))
        {
            if (edit.IsBusy) { return false; }
            int structure = _columnStructure;
            int attachment = Attachment;
            EndEdit();
            if (IsDisposingOrDisposed || Attachment != attachment || _columnStructure != structure || _edit is not null)
            {
                return false;
            }
        }

        (_columns[from], _columns[to]) = (_columns[to], _columns[from]);
        if (_focusedColumn == from) { _focusedColumn = to; }
        else if (_focusedColumn == to) { _focusedColumn = from; }

        if (UpdateColumnSet()) { NotifySortChanged(); }
        return true;
    }

    private bool UpdateColumnSet()
    {
        _columnStructure++;
        RetireMovedPositionalSort();

        // Cached rows contain one cell per column. Layout must also settle the new header and cell positions.
        ForgetRows();
        ColumnLayoutChanged();

        if (_source?.PublishedFieldSort is { } sort) { return UpdatePublishedSort(sort); }
        return _sortColumn is { } sorted &&
            (sorted.Table != this || _completedSortPosition >= 0 && !IsAtSortPosition(sorted, _completedSortPosition)) &&
            UpdateSortIndicator(null, SortDirection.None);
    }

    private bool IsAtSortPosition(TableColumn column, int position) =>
        (uint)position < (uint)_columns.Count && _columns[position] == column;

    private void RetireMovedPositionalSort()
    {
        if (_positionalSort is not { } request || IsAtSortPosition(request.Column, request.Position)) { return; }

        _positionalSort = null;
        if (_sortGeneration == request.Generation) { _sortGeneration++; }
    }

    private void ReleasePositionalSort(SortRequest request)
    {
        if (_positionalSort?.Generation == request.Generation) { _positionalSort = null; }
    }
}
