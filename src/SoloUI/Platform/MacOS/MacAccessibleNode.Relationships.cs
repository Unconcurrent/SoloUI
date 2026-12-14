namespace SoloUI.Platform.MacOS;

internal sealed partial class MacAccessibleNode
{
    internal long RowKey => Key ?? throw new KeyNotFoundException();
    internal RecordColumn ColumnToken => Identity.Column ?? throw new KeyNotFoundException();
    internal bool IsControl => Key is null && Identity.Column is null;
    internal bool IsRow => Key.HasValue && Identity.Column is null;
    internal bool IsColumn => Key is null && Identity.Column.HasValue;
    internal bool IsCell => Key.HasValue && Identity.Column.HasValue;
    internal IControlTable? Table => !IsRetired ? Control as IControlTable : null;
    internal RecordDisclosure? Disclosure => !IsRetired && IsRow && Control is IControlOutline outline
        ? outline.Disclosure(RowKey) : null;

    private string PartIdentifier => FormattableString.Invariant(
        $"{(IsCell ? "cell" : "column")}:{Server.SourceId(ColumnToken.Owner)}:{Key}");

    internal static (int Attachment, int Source, int Order, int Content, int Columns) RelationshipRevision(Control control)
    {
        if (control is not (IControlTable or IControlOutline) || control is not IControlRecordSelection selection)
        { return default; }
        var current = selection.Revision;
        var table = control as IControlTable;
        return (current.Attachment, current.Binding, current.Order, table?.ContentVersion ?? 0, table?.ColumnRevision ?? 0);
    }

    private bool TryRelationship(out ControlDescription description, out bool interrupted)
    {
        description = default;
        var expected = RelationshipRevision(Control);
        bool found = false;
        try
        {
            if (Control.Describe().Records is { } records && expected == RelationshipRevision(Control))
            {
                if (IsColumn && records is IControlTable table)
                {
                    description = table.DescribeColumn(ColumnToken);
                    found = true;
                }
                else if (Key is { } key && MacAccessibility.Binding(records) == Identity.Binding &&
                    Server.SourceId(records.SourceIdentity) == Identity.Source && records.Version == Identity.Version &&
                    (records is not IControlOutline outline || outline.Disclosure(key).Membership == Identity.Membership))
                {
                    description = Identity.Column is { } column
                        ? ((IControlTable)records).DescribeCell(key, column) : records.Describe(key);
                    found = true;
                }
            }
        }
        catch (KeyNotFoundException) { found = false; }
        interrupted = !IsRetired && !Control.IsDisposingOrDisposed && Control.Attachment == Identity.Attachment &&
            expected != RelationshipRevision(Control);
        return found && !interrupted && !IsRetired && !Control.IsDisposingOrDisposed &&
            Control.Attachment == Identity.Attachment && Control.Surface?.Host == Server.Host;
    }

    private int PartChildCount => Table is not { } table ? 0 : IsColumn ? table.Count : IsRow ? table.ColumnCount : 0;

    private MacAccessibleNode? PartChild(int index)
    {
        if (Table is not { } table || index >= PartChildCount) { return null; }
        return IsColumn ? Server.Node(Control, table.GetKey(index), Identity.Column)
            : Server.Node(Control, Key, table.ColumnAt(index));
    }

    private nuint IndexOfPart(MacAccessibleNode child)
    {
        if (Table is not { } table || child.Control != Control || !child.IsCell) { return nuint.MaxValue >> 1; }
        int index = IsColumn && Identity.Column == child.Identity.Column ? table.IndexOfKey(child.RowKey)
            : IsRow && Key == child.Key ? table.IndexOfColumn(child.ColumnToken) : -1;
        return index >= 0 ? (nuint)index : nuint.MaxValue >> 1;
    }

    private IControlRecords? CurrentRowRecords()
    {
        if (!IsRow || IsRetired) { return null; }
        var expected = RelationshipRevision(Control);
        if (Control.Describe().Records is not { } records || IsRetired || Control.IsDisposingOrDisposed ||
            expected != RelationshipRevision(Control) || Server.SourceId(records.SourceIdentity) != Identity.Source ||
            records.Version != Identity.Version || MacAccessibility.Binding(records) != Identity.Binding ||
            IsRetired || Control.IsDisposingOrDisposed || Control.Attachment != Identity.Attachment ||
            Control.Surface?.Host != Server.Host || expected != RelationshipRevision(Control) ||
            records is IControlOutline outline && outline.Disclosure(RowKey).Membership != Identity.Membership) { return null; }
        return records;
    }

    internal int Position => IsColumn && Table is { } table ? table.IndexOfColumn(ColumnToken)
        : CurrentRowRecords()?.IndexOfKey(RowKey) ?? -1;

    internal bool CanDisclose(ControlDescription description) => Disclosure is { } facts &&
        (facts.CanExpand || facts.CanCollapse) && Enabled(description) && description.State.HasFlag(ControlDescriptionState.Visible)
        && Server.Surface.CanInvokeAccessibilityAction(Control);

    internal bool SetDisclosed(bool expanded)
    {
        if (Control is not IControlOutline outline || !IsRow || !CanDisclose(Describe())) { return false; }
        var operation = Server.Surface.InvokeAccessibilityAction(Control, () =>
            new(outline.SetDisclosed(RowKey, Identity.Membership, expanded)));
        if (operation.IsCompleted) { return operation.GetAwaiter().GetResult(); }
        Server.Host.Application.Dispatcher.Post(async () => { _ = await operation; });
        return true;
    }
}
