using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly TabPage[] _soloPages, _sqlitePages;
    private readonly SplitView _sidebar;
    private readonly Panel _soloIndexes;
    private readonly Label _objectTitle = Heading("COLLECTIONS");
    private readonly TextArea _schema = Area(true);
    private readonly TextArea _columnInfo = Area(true);
    private readonly Label _tableTitle = Caption("");
    private readonly Label _range = Caption("");
    private readonly TextArea _rowInfo = Area(true);
    private readonly BrowserTable _rows = new() { Name = "Rows", Dock = Edges.Fill, Font = new("JetBrains Mono", 13) };
    private Button _addRow = null!, _editRow = null!, _deleteRow = null!, _nextRows = null!, _previousRows = null!;
    private bool _sqliteMode, _changingMode;
    private SQLiteTable? _table;
    private TableQuery? _requestedTable;
    private SQLiteRow? SelectedRow => _table?.Rows.ElementAtOrDefault(_rows.FocusedIndex);

    private void SetDatabaseMode(bool sqlite)
    {
        _requestedTable = null;
        ClearTable();
        _rows.ResetWidths();
        if (_sqliteMode == sqlite) return;
        _changingMode = true;
        try
        {
            _sqliteMode = sqlite;
            _objectTitle.Text = sqlite ? "TABLES & VIEWS" : "COLLECTIONS";
            _collections.ToolTipText = sqlite ? "Choose a table or view. SQL stays open." :
                "Choose a collection for Documents and indexes. SQL and TypeScript stay open.";
            _sidebar.Second = sqlite ? _columnInfo : _soloIndexes;
            var pages = _workspaceTabs.Pages;
            while (pages.Count != 0) pages.RemoveAt(pages.Count - 1);
            foreach (var page in sqlite ? _sqlitePages : _soloPages) pages.Add(page);
            _workspaceTabs.SelectedIndex = 0;
        }
        finally { _changingMode = false; }
    }

    private Panel BuildRows()
    {
        _columnInfo.WordWrap = true;
        _columnInfo.Font = new("JetBrains Mono", 12);
        _rows.SelectionChanged += (_, _) => { ShowRow(); return default; };
        Activate(_rows, () => EditRow(false));
        DescribeItems(_rows, (r, c) => _table != null && (uint)c < _table.Columns.Length ?
            _table.Columns[c].Description + ((uint)r < _table.Rows.Length ? $"   {_table.Rows[r].Cells[c].Kind}" : "") : null);
        _addRow = ActionButton("New row", 92, () => EditRow(true));
        _editRow = ActionButton("Edit row", 90, () => EditRow(false), style: ButtonStyle.Primary);
        _deleteRow = ActionButton("Delete…", 86, DeleteSQLiteRow);
        _previousRows = ActionButton("Previous", 90, () => MoveRows(-1));
        _nextRows = ActionButton("Next", 70, () => MoveRows(1));
        var footer = Bar(_nextRows, _previousRows, CopyCell(_rows), _range);
        footer.Dock = Edges.Bottom;
        return new Panel
        {
            Controls =
            [
                Bar(_editRow, _addRow, _deleteRow, Tool("Refresh", "refresh-cw", "Reload tables and rows.", RefreshTables), _tableTitle),
                footer,
                new SplitView
                {
                    Orientation = Orientation.Vertical,
                    Dock = Edges.Fill,
                    First = _rows,
                    Second = _rowInfo,
                    SplitterPosition = 320
                }
            ]
        };
    }

    private void ClearTable()
    {
        _table = null;
        _rows.ClearRows();
        _rowInfo.Text = _range.Text = _tableTitle.Text = _schema.Text = _columnInfo.Text = "";
        _previousRows.Enabled = _nextRows.Enabled = _addRow.Enabled = _editRow.Enabled = _deleteRow.Enabled = false;
    }

    private void ShowEmptySQLite()
    {
        _requestedTable = null;
        ClearTable();
        _tableTitle.Text = "No tables or views";
        _workspaceTabs.SelectedIndex = 2;
        SetStatus("Empty SQLite database. Run CREATE TABLE in SQL to begin.");
    }

    private async Task RefreshTables()
    {
        int revision = ++_revision;
        var names = await _session.ListCollections();
        if (revision != _revision) return;
        if (!_nodes.Keys.SequenceEqual(names)) BindNames(names);
        if (names.Count == 0) ShowEmptySQLite();
        else await ShowTable(_requestedTable != null && names.Contains(_requestedTable.Name) ? _requestedTable : new(names[0]));
    }

    private Task MoveRows(int delta) => _table == null ? Task.CompletedTask :
        ShowTable(_table.Query with { Offset = Math.Max(0, _table.Query.Offset + delta * Browse.Limit) });

    private async Task ShowTable(TableQuery query)
    {
        int revision = ++_revision;
        _requestedTable = query;
        if (_table?.Query.Name != query.Name) ClearTable();
        _addRow.Enabled = _editRow.Enabled = _deleteRow.Enabled = false;
        _rows.Enabled = false;
        _tableTitle.Text = $"Reading {query.Name}…";
        try
        {
            var table = await _session.ReadTable(query);
            if (revision != _revision) return;
            if (query.Offset > 0 && table.Rows.Length == 0)
            {
                await ShowTable(query with { Offset = 0 });
                return;
            }
            ClearTable();
            _table = table;
            _binding = true;
            try
            {
                int index = _collections.IndexOf(_nodes[query.Name]);
                if (index >= 0 && _collections.FocusedIndex != index) _collections.Select(index);
            }
            finally { _binding = false; }
            _tableTitle.Text = $"{query.Name}   {table.ReadOnly ?? table.Kind}";
            _tableTitle.ToolTipText = _tableTitle.Text;
            _schema.Text = table.Definition;
            _columnInfo.Text = "COLUMNS\n\n" + string.Join("\n\n", table.Columns.Select(c => c.Description));
            var data = new Cells(table.Rows.Length, (row, col) => table.Rows[row].Cells[col].Display,
                (col, desc) => ShowTable(query with { Sort = col, Descending = desc, Offset = 0 }));
            _rows.Bind(data, table.Columns.Select(c => new TableColumn(c.Name)
            {
                Width = 90,
                HeaderIcon = c.Key != 0 ? Lucide.Get("key") : null,
                Sortable = true
            }), query.Name);
            if ((uint)query.Sort < table.Columns.Length)
                _rows.SetSortIndicator(_rows.Columns[query.Sort], query.Descending ? SortDirection.Descending : SortDirection.Ascending);
            if (table.Rows.Length > 0) _rows.Select(0);
            _previousRows.Enabled = query.Offset > 0;
            _nextRows.Enabled = table.More;
            _addRow.Enabled = table.ReadOnly == null;
            _range.Text = table.Rows.Length == 0 ? "No rows" : $"Rows {query.Offset + 1:N0} – {query.Offset + table.Rows.Length:N0}";
            ShowRow();
            if (_workspaceTabs.SelectedIndex != 2) SetStatus(_tableTitle.Text);
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            if (revision != _revision) return;
            ClearTable();
            _tableTitle.Text = query.Name;
            _rowInfo.Text = error.Message;
            SetStatus(error.Message);
        }
        finally { if (revision == _revision) _rows.Enabled = true; }
    }

    private void ShowRow()
    {
        var row = SelectedRow;
        _editRow.Enabled = _deleteRow.Enabled = row != null && _table?.ReadOnly == null;
        _rowInfo.Text = row == null ? "" : string.Join("\n\n", row.Cells.Select((cell, i) =>
            $"{_table!.Columns[i].Name}   {cell.Kind}\n{cell.Display}"));
    }

    private async Task DeleteSQLiteRow()
    {
        if (_table is not { ReadOnly: null } table || SelectedRow is not { } row || _running || !_rows.Enabled) return;
        string key = row.RowId != null ? $"rowid {row.RowId}" : string.Join(", ",
            table.Key.Select(i => $"{table.Columns[i].Name} = {row.Cells[i].Text}"));
        await Confirm($"Delete from {table.Query.Name} where {key}? Database triggers and cascades apply.", async () =>
        {
            if (_table != table || _running || _opening || _saving) return;
            _saving = true;
            _workspaceTabs.Enabled = _collections.Enabled = false;
            try
            {
                await _session.WriteRow(table, row, new Dictionary<int, SQLiteInput>(), delete: true);
                await ShowTable(table.Query);
            }
            finally
            {
                _saving = false;
                _workspaceTabs.Enabled = _collections.Enabled = true;
            }
        });
    }
}
