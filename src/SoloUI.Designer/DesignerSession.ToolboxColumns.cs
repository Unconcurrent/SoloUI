using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly Control.DesignProjection _tableColumnReflow = new();

    private static bool NeedsTableColumnProjection(TableView table) => table.Columns.Count != 0 || table.ItemCount != 0;

    private TableToolboxColumns? ReadTableColumnProjection(TableView table, int index, TableColumn specimen, TableToolboxColumns? prior)
    {
        var reflow = table.Columns.Count == 0 ? _tableColumnReflow.BuildTableFirstColumn(table) : null;
        return table.ProjectToolboxColumns(index, specimen, prior, reflow);
    }

    private bool PlaceProjectedTableColumn(ToolboxCard card, TableView table, int index, SemanticToolboxTarget target,
        Func<bool> currentTarget, Func<bool> currentPress)
    {
        if (card.Example?.Root is not TableView { Columns.Count: > 0 } sample ||
            ReadTableColumnProjection(table, index, sample.Columns[0], null) is not { } projection || !currentTarget())
        {
            _status.Text = "Choose a visible column position whose rows and scrollbar can be previewed.";
            return false;
        }

        var design = card.Entry.Table;
        var saved = _document.Relationship(table, target.Member);
        if (design.CreateInstance() is not TableColumn child) { return false; }
        SeedToolboxModel(card, child);
        var state = child.PlacementState;
        Exception? refusal;
        projection.Reflow?.RetainForCommit();
        try
        {
            VerifyToolboxFactory(design, child);
            if (!currentTarget() || ReadTableColumnProjection(table, index, sample.Columns[0], projection) != projection) { return false; }
            if (TryInsert(table, target.Member, child, out refusal, index) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                if (!currentPress() || !IsLiveAuthoringOwner(table) || _document.Relationship(table, target.Member) != saved ||
                    child.Membership != 1 || child.PlacementState != state ||
                    !table.MatchesToolboxColumn(projection, child)) { throw new OwnedChildStructureChangedException(); }
                VerifyToolboxFactory(design, child);
                PublishPlacedInstance(position with { ColumnPlacement = target.ColumnPlacement }, child, design);
                return true;
            }
        }
        catch (InvalidOperationException failure) { refusal = failure; }
        finally { projection.Reflow?.ReleaseFromCommit(); }

        if (!table.IsDisposingOrDisposed && _document.Find(child) is null && child.Table == table &&
            child.Membership == 1 && child.PlacementState == state)
        {
            table.RemoveColumn(child);
        }
        if (IsActive) { _status.Text = refusal?.Message ?? "The table did not retain the previewed column."; }
        return false;
    }
}
