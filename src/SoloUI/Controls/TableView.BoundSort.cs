namespace SoloUI.Controls;

/// <content>Projection of a typed binding's confirmed order onto this table's columns.</content>
public partial class TableView
{
    private (SortRequest Request, object Origin)? _boundSort;
    private (TableColumn? Column, SortDirection Direction)? _sortBeforeSourceChange;

    private protected override void RefreshSourceState()
    {
        if (_source?.PublishedFieldSort is not { } sort) { return; }
        var before = (_sortColumn, _sortDirection);
        if (UpdatePublishedSort(sort)) { _sortBeforeSourceChange ??= before; }
    }

    private protected override void PublishSourceChanges()
    {
        var failures = default(CleanupFailures);
        failures.Capture(this, static table => table.PublishEditorUpdate());
        var before = _sortBeforeSourceChange;
        _sortBeforeSourceChange = null;
        if (before is { } previous && previous != (_sortColumn, _sortDirection))
        {
            failures.Capture(this, static table => table.NotifySortChanged());
        }
        failures.ThrowIfAny();
    }

    private void ResetOrReadPublishedSort()
    {
        if (_source?.PublishedFieldSort is { } sort)
        {
            if (UpdatePublishedSort(sort)) { NotifySortChanged(); }
        }
        else { SetSort(null, SortDirection.None); }
    }

    private bool UpdatePublishedSort(ConfirmedFieldSort sort)
    {
        var column = sort.Field is { } field ? FindSortColumn(field, sort.Origin) : null;
        return UpdateSortIndicator(column, column is null ? SortDirection.None : sort.Direction);
    }

    private TableColumn? FindSortColumn(TableField field, object? origin)
    {
        // A pending header may prefer its column only for its own publication, not for another query of the same field.
        if (_boundSort is { } attempt && ReferenceEquals(attempt.Origin, origin) && IsCurrentSort(attempt.Request))
        {
            return attempt.Request.Column;
        }

        if (_sortColumn is { } current && current.Table == this && current.Binding?.Field == field) { return current; }
        foreach (var column in _columns)
        {
            if (column.Binding?.Field == field) { return column; }
        }

        return null;
    }

    private async ValueTask<Result<Exception>> SortBoundColumnAsync(SortRequest request, ColumnBinding binding, SortDirection direction)
    {
        var origin = new object();
        _boundSort = (request, origin);
        try
        {
            var result = await request.Source.SortFromHeaderAsync(binding.Field, direction, origin);
            if (!IsCurrentSort(request)) { return default; }
            if (result.IsSuccess)
            {
                if (request.Source.PublishedFieldSort is { } published)
                {
                    // An unattached table did not receive the source notification. Read the latest order, never the request.
                    if (Window is null && UpdatePublishedSort(published)) { NotifySortChanged(); }
                }
                else { SetSort(direction == SortDirection.None ? null : request.Column, direction); }
            }
            return result;
        }
        finally
        {
            if (_boundSort?.Request.Generation == request.Generation) { _boundSort = null; }
        }
    }
}
