using SoloUI;
using SoloUI.Controls;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private static readonly string[] _storage = ["TEXT", "INTEGER", "REAL", "BLOB", "NULL"];

    private async Task EditRow(bool insert)
    {
        if (_table is not { ReadOnly: null } table || _running || _saving || !_rows.Enabled) return;
        var original = insert ? null : SelectedRow;
        if (!insert && original == null) return;
        using var dialog = new RowEditor(this, table, original);
        var result = await dialog.ShowDialogAsync(this);
        if (result.IsSuccess && result.Value == DialogResult.Yes && table == _table)
        {
            await ShowTable(table.Query);
            SetStatus(insert ? "Row inserted." : "Row saved.");
        }
    }

    private sealed class RowEditor : Dialog
    {
        private readonly Dictionary<int, SQLiteInput> _changes = [];
        private readonly BrowserTable _fields = new() { Dock = Edges.Fill, FillColumn = 0 };
        private readonly TextArea _value = Area(false);
        private readonly ComboBox _kinds = new() { Dock = Edges.Left, Size = new(130, 30), Items = _storage };
        private readonly Label _description = Heading("");
        private readonly TextArea _status = Area(true);
        private readonly Button _save, _reset;
        private readonly Cells _cells;
        private readonly BrowserWindow _browser;
        private readonly SQLiteTable _table;
        private readonly SQLiteRow? _original;
        private bool _insert => _original == null;
        private int _selected = -1;
        private bool _loading;

        internal RowEditor(BrowserWindow owner, SQLiteTable snapshot, SQLiteRow? row)
        {
            _browser = owner;
            _table = snapshot;
            _original = row;
            Title = $"{(_insert ? "New row" : "Edit row")} — {_table.Query.Name}";
            Size = new(760, 474);
            MinimumSize = new(590, 380);
            _value.ShowLineNumbers = false;
            _status.WordWrap = true;
            _status.Dock = Edges.Bottom;
            _status.Size = new(0, 64);
            _save = _browser.ActionButton(_insert ? "Insert row" : "Save row", 116, Save, style: ButtonStyle.Primary);
            _reset = _browser.ActionButton(_insert ? "Use default" : "Reset field", 116, () =>
            {
                _changes.Remove(_selected);
                Load();
                return Task.CompletedTask;
            });
            var cancel = new Button { Text = "Cancel", Dock = Edges.Right, Size = new(94, 30) };
            cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; return default; };
            CancelButton = cancel;
            _cells = new Cells(_table.Columns.Length, (i, col) =>
            {
                bool changed = _changes.TryGetValue(i, out var edit);
                return col == 0 ? (changed ? "• " : "") + _table.Columns[i].Name :
                    changed ? edit.Kind : _original?.Cells[i].Kind ?? (_table.Columns[i].Generated ? "generated" : "default");
            });
            _fields.Bind(_cells, [Column("Column", 128), Column("Value", 92)]);
            _fields.SelectionChanged += (_, _) => { Load(); return default; };
            _value.TextChanged += (_, _) => { Changed(); return default; };
            _kinds.SelectionChanged += (_, _) => { Changed(); return default; };
            var footer = Bar(_save, cancel, Caption("Changes apply together when you save."));
            footer.Dock = Edges.Bottom;
            Controls.Add(new Panel
            {
                Dock = Edges.Fill,
                Padding = new(12),
                Controls =
                [
                    footer, _status,
                    new SplitView
                    {
                        Dock = Edges.Fill,
                        SplitterPosition = 248,
                        First = _fields,
                        Second = new Panel { Padding = new(8), Controls = [_description, Bar(_kinds, _reset), _value] }
                    }
                ]
            });
            _fields.Select(_insert ? 0 : Math.Clamp(_browser._rows.FocusedColumn, 0, _table.Columns.Length - 1));
            Load();
        }

        private void Load()
        {
            if ((uint)_fields.FocusedIndex >= _table.Columns.Length) return;
            _selected = _fields.FocusedIndex;
            var column = _table.Columns[_selected];
            _loading = true;
            _description.Text = _description.ToolTipText = column.Description;
            var cell = _original?.Cells[_selected];
            if (!_changes.TryGetValue(_selected, out var input))
                input = new(cell?.Kind ?? SuggestedKind(column), cell is { Kind: not "NULL" } c ? c.Display : "");
            _kinds.SelectedIndex = Array.IndexOf(_storage, input.Kind);
            _kinds.Enabled = !column.Generated;
            _value.Text = input.Text;
            _value.Document.ClearHistory();
            _loading = false;
            Update();
        }

        private void Changed()
        {
            if (_loading || _selected < 0 || (uint)_kinds.SelectedIndex >= _storage.Length) return;
            string kind = _storage[_kinds.SelectedIndex];
            _changes[_selected] = new(kind, _value.Text);
            Update();
        }

        private void Update()
        {
            bool changed = _changes.ContainsKey(_selected);
            _reset.Enabled = changed;
            _save.Enabled = _insert || _changes.Count != 0;
            _value.Enabled = _kinds.Enabled && _kinds.SelectedIndex != 4;
            _status.Text = !_kinds.Enabled ? "SQLite calculates this column." :
                _kinds.SelectedIndex == 3 ? "Enter hexadecimal bytes, for example 00FF." :
                _insert && !changed ? "Untouched columns use their database default. Select NULL for an explicit null." :
                "Select the SQLite storage class. Empty text and NULL are distinct.";
            _cells.Refresh(_selected);
        }

        private async Task Save()
        {
            if (_browser._saving) return;
            _browser._saving = true;
            Enabled = false;
            try
            {
                await _browser._session.WriteRow(_table, _original, _changes);
                DialogResult = DialogResult.Yes;
            }
            catch (Exception error) when (BrowserSession.IsUserError(error)) { _status.Text = error.Message; }
            finally { _browser._saving = false; Enabled = true; }
        }
    }

    private static string SuggestedKind(SQLiteColumn column)
    {
        var type = column.Type.ToUpperInvariant();
        if (type.Contains("INT", StringComparison.Ordinal)) return "INTEGER";
        if (type.Contains("REAL", StringComparison.Ordinal) || type.Contains("FLOA", StringComparison.Ordinal) ||
            type.Contains("DOUB", StringComparison.Ordinal)) return "REAL";
        return type == "BLOB" ? "BLOB" : "TEXT";
    }
}
