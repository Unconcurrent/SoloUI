using SoloUI;
using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private readonly BrowserTable _fields = new()
    {
        FillColumn = 1,
        Name = "Document fields",
        Dock = Edges.Fill,
        Font = new("JetBrains Mono", 12)
    };
    private readonly Label _fieldLabel = Caption("");
    private readonly Label _document = Caption("");
    private readonly Label _changeCount = Caption("");
    private readonly TextArea _edit = Area(false);
    private readonly Dictionary<string, TextBox> _temporal = new(StringComparer.Ordinal)
    {
        [nameof(DateOnly)] = new TemporalPicker<DateOnly>(),
        [nameof(TimeOnly)] = new TemporalPicker<TimeOnly>(),
        [nameof(DateTime)] = new TemporalPicker<DateTime>(),
        [nameof(DateTimeOffset)] = new TemporalPicker<DateTimeOffset>(),
        [nameof(TimeSpan)] = new TemporalPicker<TimeSpan>()
    };
    private readonly Label _timeHint = Caption("");
    private TextField _activeEditor = null!;
    private readonly ComboBox _choice = new() { Dock = Edges.Top, Size = new(0, 30) };
    private readonly ComboBox _variant = new() { Dock = Edges.Top, Size = new(0, 30), Visible = false };
    private readonly TextBox _newField = new() { Dock = Edges.Fill, Placeholder = "Field name" };
    private readonly Dictionary<(string Name, long? Id), DocumentDraft> _drafts = [];
    private DocumentDraft? _draft;
    private string[] _keys = [];
    private bool _saving { get; set { field = value; RefreshCommands(); } }
    private bool _loadingField;
    private bool _rawEdit;
    private Button _follow = null!, _save = null!, _delete = null!, _inside = null!, _parent = null!, _null = null!, _remove = null!;
    private Button _add = null!, _rename = null!, _up = null!, _down = null!, _raw = null!, _reset = null!;
    private Button _importBytes = null!, _exportBytes = null!, _index = null!, _unique = null!, _chooseTarget = null!;
    private Panel _body = null!;
    private (string, long?) CurrentKey => (_page!.Query.Name, _row?.Id);
    private Model FieldType(string key) => _draft != null && key != "" ? _draft.TypeAt(key) : Model.Unknown;
    private string Field => (uint)_fields.FocusedIndex < _keys.Length ? _keys[_fields.FocusedIndex] : "";

    private Button Tool(string name, string icon, string? help, Func<Task> action, Edges dock = Edges.Right)
    {
        var button = ActionButton("", 32, action, dock);
        button.Name = name;
        button.Icon = Lucide.Get(icon);
        button.ToolTipText = help ?? name;
        return button;
    }

    private static Panel Bottom(params Control[] controls)
    {
        var bar = Bar(controls);
        bar.Dock = Edges.Bottom;
        return bar;
    }

    private Panel BuildInspector()
    {
        _variant.ToolTipText = "Choose the document type. Fields specific to the previous case will be removed in the draft.";
        _variant.SelectionChanged += (_, _) => { if (!_loadingField) SelectVariant(); return default; };
        _fields.ToolTipText = "Select any field. Enter opens its children or follows its target.";
        _fields.SelectionChanged += (_, _) => { if (!_loadingField) LoadField(); return default; };
        Activate(_fields, OpenValue);
        _edit.ShowLineNumbers = false;
        _activeEditor = _edit;
        _timeHint.Dock = Edges.Top;
        _timeHint.Size = new(0, 28);
        _timeHint.Font = new("JetBrains Mono", 11);
        _timeHint.Visible = false;
        foreach (var (name, picker) in _temporal)
        {
            picker.Name = name;
            picker.Dock = Edges.Top;
            picker.Size = new(0, 34);
            picker.Visible = false;
            picker.TextChanged += (_, _) => { if (picker == _activeEditor && !_loadingField) Stage(); return default; };
        }
        _edit.WordWrap = true;
        _edit.TextChanged += (_, _) => { if (_edit.Visible && !_loadingField) Stage(); return default; };
        _choice.SelectionChanged += (_, _) => { if (!_loadingField && _choice.Visible) ChooseValue(); return default; };
        _save = ActionButton("Commit document", 160, CommitDocument, style: ButtonStyle.Primary);
        _delete = Tool("Delete document", "trash", Explain("Delete…"), DeleteRow, Edges.Left);
        _follow = ActionButton("Follow", 74, Follow);
        _chooseTarget = ActionButton("Choose…", 88, ChooseTarget);
        _parent = Tool("Parent", "arrow-up-left", "Return to the parent and select this field.", ParentField, Edges.Left);
        _inside = ActionButton("Open", 65, OpenValue, Edges.Left);
        _inside.ToolTipText = "Inspect this object or collection. Enter also opens the selected value.";
        _add = Tool("Add", "plus", "Add a field or insert an item after the selected item.", () => Mutate(AddField));
        _rename = Tool("Rename", "pencil", "Rename the selected key using the name alongside.", () => Mutate(d =>
            d.Rename(Field, _newField.Text)));
        _up = Tool("Move up", "arrow-up", "Move this item up.", () => Mutate(d => d.Move(Field, -1)));
        _down = Tool("Move down", "arrow-down", "Move this item down.", () => Mutate(d => d.Move(Field, 1)));
        _remove = Tool("Remove", "minus", "Remove the field or array item. This differs from storing null.", () => Mutate(d =>
        {
            d.Remove(Field);
            return Field;
        }));
        _null = ActionButton("Null", 52, () => Assign(null));
        _null.ToolTipText = "Store an explicit null. The field remains present.";
        _reset = Tool("Set value", "square-plus", "Store a value even when the field is missing or empty.", () =>
            Assign(FieldType(Field).Initial()));
        _raw = ActionButton("JSON", 60, () => { LoadField(!_rawEdit); return Task.CompletedTask; });
        _raw.ToolTipText = "Switch between the field editor and its JSON representation. Dates and decimals use display strings.";
        _importBytes = Tool("Import bytes", "file-up", "Replace the binary value from a local file.", () => Binary(true));
        _exportBytes = Tool("Export bytes", "file-down", "Save the binary value to a local file.", () => Binary(false));
        _index = Tool("Add index", "list-plus", Explain("Add index"), () => ChangeIndex(Field, IndexAction.Create));
        _unique = Tool("Unique index", "key-round", Explain("Unique index"), () => ChangeIndex(Field, IndexAction.Unique));
        _body = new Panel
        {
            Dock = Edges.Fill,
            Controls =
            [
                Bar(_parent, _unique, _index, _document), _variant,
                Bottom(_delete, _save, ActionButton("Discard", 79, Discard), _changeCount),
                new Panel
                {
                    Dock = Edges.Bottom, Size = new(0, 140),
                    Controls = [Bar(_raw, _reset, _null, _importBytes, _exportBytes, _fieldLabel),
                        _choice, .. _temporal.Values, _timeHint, _edit]
                },
                Bottom(_add, _rename, _remove, _up, _down, _inside, _follow, _chooseTarget, _newField),
                _fields
            ]
        };
        return new Panel { MinimumSize = new(356, 366), Padding = new(4), Controls = [BuildPicker(), _body] };
    }

    private static string Display(Document row, string field, Model contract, bool copy = false)
    {
        if (row.Captions.TryGetValue(field, out var caption)) return caption;
        if (!row.Values.TryGetPropertyValue(field, out var value)) return copy ? "" : "(absent)";
        if (value == null) return "null";
        if (copy) return value is System.Text.Json.Nodes.JsonValue ? value.ToString() : value.ToJsonString();
        return row.Field(contract, field).Summary(value).ReplaceLineEndings(" ");
    }

    private void Inspect(Document? row, string field = "", bool create = true)
    {
        if (_page == null) return;
        if (row == null && create && !_new) _beforeNew = _row == null ? null : Here;
        if (row != null || !create) _beforeNew = null;
        _selecting = true;
        try
        {
            if (row == null) _grid.ClearSelection();
            else if (_row != row) _grid.Select(Array.IndexOf(_page.Rows, row));
        }
        finally { _selecting = false; }
        _new = row == null && create;
        BindInspector(row, field);
    }

    private void BindInspector(Document? row, string field)
    {
        if (_page == null) return;
        ClosePicker();
        _draft = row == null && !_new ? null : _drafts.GetValueOrDefault(CurrentKey) ??
            new(_page.Query with { Scalar = _page.Scalar }, row, _page.Contract);
        _delete.Enabled = row != null;
        _delete.ToolTipText = row != null ? Explain("Delete…") : "Select an existing document to delete it.";
        ShowFields(_draft?.Path ?? [], field);
    }

    private void ShowFields(string[] path, string select)
    {
        if (_page == null) return;
        _draft?.Open(path);
        _parent.Enabled = _draft?.Path.Length > 0;
        var title = _new ? "New document" : _row == null ? "No selection" : $"{_page.Query.Name}  {_page.Fields[0]} {_row.Id}";
        var caption = _row == null ? "" : Document.Caption(_row.Values, _page.Contract, _row.Id, false);
        _document.Text = _draft?.Path.Length > 0 ? title + _draft.Location : $"{title}  {caption}";
        _document.Font = new("JetBrains Mono", 13, 600);
        _document.ToolTipText = _document.Text;
        _keys = _draft?.Keys(_page.Relations.Keys).Where(key => !IsDiscriminator(key)).ToArray() ?? [];
        _loadingField = true;
        BindVariant();
        _fields.Bind(new Cells(_keys.Length, (r, c) => FieldCell(_keys[r], c)),
            [Column("Field", 94), Column("Value", 136), Column("Type", 94)]);
        if (_keys.Length > 0) _fields.Select(Math.Max(0, Array.IndexOf(_keys, select)));
        _loadingField = false;
        LoadField();
        SetSaveAvailable(_draft?.Dirty == true);
    }

    private string FieldCell(string key, int column)
    {
        if (column == 0 || _draft == null) return key;
        var type = FieldType(key);
        if (column == 2) return type.Label;
        if (_draft.Errors.TryGetValue(_draft.Address(key), out var invalid)) return invalid.Text;
        if (_draft.AtRoot && _draft.Links.TryGetValue(key, out var links)) return LinkEdit.Names(links.Current);
        if (_draft.AtRoot && _row?.Captions.TryGetValue(key, out var label) == true) return label;
        if (!_draft.Contains(key)) return type.Many ? "Related items" : "(absent)";
        return type.Summary(_draft.Get(key));
    }

    private static TableColumn Column(string text, int width) => new(text) { Width = width, Sortable = false };

    private void SetSaveAvailable(bool changed)
    {
        UpdatePending();
        _changeCount.Text = changed ? "  " + CountLabel(_draft!.ChangedFields.Length, "field", "fields") : "";
        _changeCount.ToolTipText = "Top-level document or relationship fields changed. Nested edits within one field count once.";
        _save.Enabled = changed && _draft?.Errors.Count == 0;
        _save.ToolTipText = _save.Enabled ? Explain("Commit document") :
            changed ? "Correct invalid fields before committing." : "Edit a field in this document before committing.";
    }
}
