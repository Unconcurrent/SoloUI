using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private static void DescribeItems(ItemView view, Func<int, int, string?> describe)
    {
        string? original = view.ToolTipText;
        view.PointerMove += (_, e) =>
        {
            var point = e.GetPosition(view);
            int row = view.HitTestRow(point);
            int column = view is TableView table ? table.HitTestColumn(point) : -1;
            string? text = row < 0 && column < 0 ? null : describe(row, column);
            view.ToolTipText = text ?? original;
            return default;
        };
    }

    private void SetupHelp()
    {
        _filePath.ToolTipText = "Enter an absolute path inside this database and press Enter.";
        _fileTree.ToolTipText = "Select an entry for the preview. Press Enter to open it.";
        _triggers.ToolTipText = "Select a handler to inspect the code that installed it.";
        _diagnostics.ToolTipText = "Select a problem to focus the affected source text.";
        _choice.ToolTipText = "Choose a value allowed by the selected field type.";
        _mode.ToolTipText = "Switch between a SQL condition and a named full-text search index.";
        _sql.ToolTipText = "Enter SQL for the current database. Complete any transaction in this batch.";
        _resultSets.ToolTipText = "Choose a result from the last SQL batch.";
        _newField.ToolTipText = "Enter a new field name and choose Add. The field value uses JSON.";
        _types.ToolTipText = "Live TypeScript declarations for the open database and its collections.";
        _console.ToolTipText = "Select raw console output here to copy it.";
        DescribeItems(_collections, (row, _) => $"Open {_collections.NodeAt(row).Text} and its schema.");
        DescribeItems(_indexes, (row, _) => _indexNodes.GetValueOrDefault(_indexes.NodeAt(row))?.Name);
        DescribeItems(_fileTree, (row, _) => _fileTree.NodeAt(row).Text);
        DescribeItems(_values, (row, _) => _values.NodeAt(row).Text);
        DescribeItems(_fields, (row, _) => (uint)row < _keys.Length ?
            $"{_keys[row]}  {FieldType(_keys[row]).Label}   {_fields.Items?.GetCell(row, 1)}" : null);
        DescribeItems(_grid, GridHint);
        DescribeItems(_diagnostics, (row, _) => (uint)row < _issues.Count ? _issues[row].Message : null);
        DescribeItems(_sqlGrid, (row, col) => row >= 0 && col >= 0 ? _sqlGrid.Items?.GetCell(row, col) : null);
    }

    private string? GridHint(int row, int column)
    {
        if (_page == null || (uint)column >= _page.Fields.Length) return null;
        string key = _page.Fields[column];
        string index = column == 0 ? "Physical row" : _page.Indexed(key) ? "Indexed" : "No ordering index";
        string type = column == 0 ? "Int64" : _page.Contract.Field(key).Label;
        string hint = _page.Query.SearchIndex != null ? "Clear search to sort." : "Click the header to sort or reverse.";
        if (row >= 0) hint = _grid.Items?.GetCell(row, column) ?? "";
        return $"{key}  {type}  {index}    {hint}" + (row < 0 ? " Double-click a divider to fit visible cells." : "");
    }

    private static string? Explain(string action) => action switch
    {
        "Sidebar" => "Hide or restore the collections and indexes without changing the selection.",
        "About" => "About SoloDB Browser, acknowledgments and license.",
        "Open database…" => "Open a SoloDB or SQLite database.",
        "Close database" => "Review unsaved work and close this database. SoloDB Browser stays open.",
        "Stop callback" => "Interrupt the currently running database event handler.",
        "Previous" => "Read the previous page in the current order.",
        "Next" => "Read the next page in the current order.",
        "New" => "Start a document draft in this collection. Discard returns to the selected row.",
        "Refresh" => "Reload this view from the database and keep pending drafts.",
        "Back" => "Return to the previous location and restore its selection.",
        "Apply" => "Apply the chosen filter or search and start at the first page.",
        "Drop…" => "Remove the selected index after confirmation. Documents are preserved.",
        "Rebuild" => "Select a search index to rebuild it from the collection.",
        "Verify" => "Select a search index to check it for problems.",
        "Optimize" => "Select a search index to optimize it.",
        "Commit all" => "Save all document drafts and staged file imports in one transaction.",
        "Edit draft" => "Return to the invalid field or most recent edit without committing it.",
        "Open destination folder" => "Open the folder for this staged import without writing the file.",
        "Discard…" => "Remove the selected pending change after confirmation.",
        "Open selected" => "Open the selected folder or inspect the selected database file.",
        "Go" => "Navigate to the entered path in the database file system.",
        "Import…" => "Stage a local file for import into this folder. Review it in Drafts.",
        "Export…" => "Save a local copy of the selected database file.",
        "Review changes" => "Review pending imports and document edits together in Drafts.",
        "Commit document" => "Write this document to the open database now. Other drafts stay pending.",
        "Delete…" => "Delete the selected document from the database after confirmation.",
        "Follow" => "Open the related records. Back returns to this document.",
        "Discard" => "Abandon pending changes to this document only.",
        "Unique index" => "Index this field now and enforce unique values.",
        "Add index" => "Create an index on the selected field now.",
        "Add" => "Add the named JSON field to the current draft.",
        "Run" => "Execute the entire editor against the open database. Ctrl+Enter or Command+Enter.",
        "Stop" => "Available while running. Interrupt the operation and keep any committed changes.",
        "Watch edits" => "Append an OnUpdated handler for this collection. Run installs it.",
        "Save as…" => "Save the editor text to a local file.",
        "Open…" => "Load a local file into this editor without executing it.",
        "Autocomplete" => "Offer completions at the caret. Ctrl+Space.",
        "Clear output" => "Clear the results without changing the query.",
        "Remove" => "Unregister the selected handler from the open database.",
        "Hide output" => "Collapse or restore the lower pane. Run always reveals the results.",
        _ => null
    };
}
