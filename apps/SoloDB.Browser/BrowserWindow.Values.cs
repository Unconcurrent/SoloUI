using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using SoloUI;

namespace SoloDB.Browser;

internal sealed partial class BrowserWindow
{
    private Action[] _options = [];

    private Relation? CurrentRelation => _draft?.AtRoot == true ? _page?.Relations.GetValueOrDefault(Field) : null;

    private void LoadField(bool raw = false)
    {
        if (_page == null) return;
        _loadingField = true;
        try
        {
            string key = Field;
            var type = FieldType(key);
            var linked = CurrentRelation;
            bool selected = _draft != null && key != "";
            var value = selected && _draft!.Contains(key) ? _draft.Get(key) : null;
            bool container = value is JsonObject or JsonArray || type.Value.Record || type.Value.Sequence ||
                type.Value.Map || type.Value.Tuple;
            ConfigureActions(key, linked, selected, container);
            var invalid = selected ? _draft!.Errors.GetValueOrDefault(_draft.Address(key)) : null;
            ConfigureEditor(key, invalid?.Location.Raw ?? raw, selected, type, value, container, invalid);
        }
        finally { _loadingField = false; }
    }

    private void ConfigureEditor(string key, bool raw, bool selected, Model type, JsonNode? value, bool container,
        DocumentDraft.Invalid? invalid)
    {
        var linked = CurrentRelation;
        _rawEdit = raw;
        selected &= !IsDiscriminator(key);
        bool editable = selected && linked == null;
        _raw.Visible = editable && (!type.Raw || container);
        _raw.Text = raw ? "Form" : "JSON";
        _null.Visible = editable && type.CanBeNull;
        ValueActions(type, value, editable);
        _fieldLabel.Text = selected ? $"{key}  {type.Label}" : "Select a field";
        _fieldLabel.ToolTipText = selected ? _document.Text + "[" + JsonOutput.Quote(key) + "]  " +
            (type.Raw ? "Dynamic or conflicting descriptions. Edit JSON explicitly." : type.Value.Encoding) : "";
        _choice.Visible = editable && !raw && BindOptions(type.Value, value);
        BindFieldEditor(type, editable, raw, container, !selected ? "" : invalid?.Text ?? EditorText(type, value, raw), invalid?.Reason);
        if (linked != null) _ = DescribeLinks(_draft!, key, linked);
    }

    private void BindFieldEditor(Model type, bool editable, bool raw, bool container, string text, string? error)
    {
        _activeEditor.Visible = false;
        if (_activeEditor != _edit)
        {
            _activeEditor.Text = "";
            _activeEditor.Document.ClearHistory();
        }
        _activeEditor = editable && !raw && _temporal.TryGetValue(type.Value.Name, out var picker) ? picker : _edit;
        _timeHint.Visible = _activeEditor != _edit;
        _activeEditor.ReadOnly = !editable || !raw && (container || type.Value.Binary);
        _activeEditor.ToolTipText = error ?? _fieldLabel.ToolTipText;
        _activeEditor.Text = text;
        _activeEditor.Document.ClearHistory();
        _activeEditor.Visible = !_choice.Visible || type.Value.Flags || type.Value.EnumNames.Count > 0;
        TimeHint(error);
    }

    private void TimeHint(string? error = null)
    {
        if (!_timeHint.Visible) return;
        _timeHint.ToolTipText = _timeHint.Text = error ?? _activeEditor.Name switch
        {
            "DateTimeOffset" => "Alt+↓  Stored in UTC to milliseconds",
            "DateTime" => "Alt+↓  Local, UTC or unspecified · 7 digits",
            "DateOnly" => "Alt+↓  Calendar · yyyy-MM-dd",
            "TimeSpan" => "Alt+↓  Signed days and time · milliseconds",
            _ => "Alt+↓  Choose time · milliseconds"
        };
    }

    private void ValueActions(Model type, JsonNode? value, bool selected)
    {
        _reset.Visible = selected && !type.Raw && (value == null || type.Value.Name == "Guid");
        _reset.ToolTipText = type.Value.Name == "Guid" ? "Generate a new GUID for this field." : "Store an explicit default.";
        _importBytes.Visible = _exportBytes.Visible = type.Value.Binary;
        _exportBytes.Enabled = value != null;
    }

    private bool IsDiscriminator(string key) => _draft?.ContainerContract.IsShapeField(key) == true;

    private void ConfigureActions(string key, Relation? linked, bool selected, bool container)
    {
        var type = FieldType(key);
        bool array = _draft?.Container is JsonArray;
        bool tuple = _draft?.ContainerType.Tuple == true;
        bool scalar = _draft is { Scalar: true, AtRoot: true };
        _follow.Visible = _chooseTarget.Visible = linked != null;
        _follow.Enabled = linked != null && (_row != null || _draft!.Links.ContainsKey(key));
        _chooseTarget.ToolTipText = $"Find, inspect and link {linked?.Target}. The change stays in this draft.";
        _inside.Visible = container && linked == null;
        _inside.Enabled = selected;
        _add.Visible = _remove.Visible = !tuple && !scalar && linked == null;
        _add.Enabled = _draft != null;
        _remove.Enabled = selected && _draft!.Contains(key) && !IsDiscriminator(key);
        _up.Visible = _down.Visible = array && !tuple;
        _up.Enabled = _fields.FocusedIndex > 0;
        _down.Enabled = selected && _fields.FocusedIndex < _keys.Length - 1;
        _rename.Visible = _newField.Visible = !array && !scalar && linked == null;
        _rename.Enabled = _newField.Enabled = _draft != null;
        _rename.Enabled &= selected && !IsDiscriminator(key) && !_draft!.ContainerType.Fields.ContainsKey(key);
        _newField.Placeholder = _draft?.ContainerType.Key is { } k ? $"New {k.Label} key" : "Field name";
        ConfigureIndex(key, type, selected, scalar);
    }

    private void ConfigureIndex(string key, Model type, bool selected, bool scalar)
    {
        _index.Visible = _unique.Visible = _draft?.AtRoot == true && !type.Many && !scalar;
        _index.Enabled = _unique.Enabled = selected && !_page!.Indexed(key);
    }

    private static string EditorText(Model type, JsonNode? value, bool raw)
    {
        if (!raw && type.Value.Binary && value != null)
        {
            var bytes = Convert.FromBase64String(value.ToString());
            return $"{bytes.Length:N0} bytes\n{Convert.ToHexString(bytes.AsSpan(0, Math.Min(64, bytes.Length)))}";
        }
        if (!raw && value is JsonObject or JsonArray) return type.Summary(value) + ". Open to edit individual fields.";
        return type.EditText(value, raw);
    }

    private static BigInteger ToggleFlag(bool flags, BigInteger mask, BigInteger flag, bool enabled) =>
        !flags || flag == 0 ? flag : enabled ? mask & ~flag : mask | flag;

    private bool BindOptions(Model type, JsonNode? value)
    {
        var options = new List<(string Name, Action Select)>();
        int current = -1;
        if (type.Encoding == "boolean")
        {
            foreach (bool b in new[] { true, false })
            {
                if (value?.ToString().Equals(b.ToString(), StringComparison.OrdinalIgnoreCase) == true) current = options.Count;
                options.Add((b ? "True" : "False", () => SetAndRefresh(JsonValue.Create(b))));
            }
        }
        foreach (var (literal, name) in type.EnumNames)
        {
            BigInteger flag = BigInteger.Parse(literal, CultureInfo.InvariantCulture);
            bool enabled = BigInteger.TryParse(value?.ToString(), out var mask) && (flag == 0 ? mask == 0 : (mask & flag) == flag);
            if (value?.ToString() == literal) current = options.Count;
            string caption = type.Flags ? (enabled ? "Remove " : "Add ") + name : name;
            options.Add(($"{caption} ({literal})", () =>
            {
                var next = ToggleFlag(type.Flags, mask, flag, enabled);
                SetAndRefresh(JsonNode.Parse(next.ToString(CultureInfo.InvariantCulture)));
            }
            ));
        }
        foreach (var (tag, variant) in type.Cases)
        {
            if (value?["Tag"]?.ToString() == tag.ToString(CultureInfo.InvariantCulture)) current = options.Count;
            options.Add((variant.Label, () => ChangeShape(variant, "Tag", JsonValue.Create(tag)!)));
        }
        foreach (var (name, variant) in type.Alternatives)
        {
            if (value?["$type"]?.ToString() == name) current = options.Count;
            options.Add((variant.Label, () => ChangeShape(variant, "$type", JsonValue.Create(name)!)));
        }
        _options = options.Select(o => o.Select).ToArray();
        _choice.Items = options.Select(o => o.Name).ToArray();
        _choice.SelectedIndex = type.Flags ? -1 : current;
        return options.Count != 0;
    }

    private void ChangeShape(Model variant, string key, JsonNode tag)
    {
        var type = FieldType(Field).Value;
        SetAndRefresh(type.ChangeShape(_draft!.Get(Field) as JsonObject, variant, key, tag));
    }

    private void ChooseValue()
    {
        if ((uint)_choice.SelectedIndex < _options.Length) _options[_choice.SelectedIndex]();
    }

    private void Stage()
    {
        if (_draft == null || Field == "" || _saving || _activeEditor.ReadOnly) return;
        try
        {
            var value = FieldType(Field).ParseEdit(_activeEditor.Text, _rawEdit);
            FieldType(Field).ValidateDictionaries(value);
            _activeEditor.ToolTipText = _fieldLabel.ToolTipText;
            TimeHint();
            _draft.Set(Field, value);
            if (FieldType(Field).Raw) _inside.Visible = value is JsonObject or JsonArray;
            UpdateDraft();
        }
        catch (Exception error) when (BrowserSession.IsUserError(error))
        {
            _draft.Errors[_draft.Address(Field)] = new(new(_draft.Path, Field, _rawEdit), _activeEditor.Text, error.Message);
            UpdateDraft();
            _activeEditor.ToolTipText = error.Message;
            TimeHint(error.Message);
            SetStatus($"{Field}: {error.Message}");
        }
    }

    private void UpdateDraft()
    {
        if (_draft == null) return;
        _draft.LastEdit = new(_draft.Path, Field, _rawEdit);
        bool dirty = _draft.Dirty;
        if (dirty) _drafts[CurrentKey] = _draft;
        else _drafts.Remove(CurrentKey);
        SetSaveAvailable(dirty);
        if (_row != null && _grid.Items is Cells rows) rows.Refresh(_grid.FocusedIndex);
        if (_fields.Items is Cells cells && _fields.FocusedIndex >= 0) cells.Refresh(_fields.FocusedIndex);
        SetStatus($"{_document.Text}   Pending documents  {_drafts.Count}");
    }

    private void SetAndRefresh(JsonNode? value)
    {
        if (_draft == null || Field == "") return;
        _draft.Set(Field, value);
        UpdateDraft();
        LoadField();
    }

    private Task Assign(JsonNode? value)
    {
        SetAndRefresh(value);
        return Task.CompletedTask;
    }

    private Task Mutate(Func<DocumentDraft, string> change)
    {
        if (_draft == null) return Task.CompletedTask;
        var key = change(_draft);
        _newField.Text = "";
        ShowFields(_draft.Path, key);
        UpdateDraft();
        return Task.CompletedTask;
    }

    private string AddField(DocumentDraft draft) => draft.Add(_newField.Text,
        draft.Container is JsonArray && Field != "" ? Field : null);

    private Task ParentField()
    {
        if (_draft?.Path is { Length: > 0 } path) ShowFields(path[..^1], path[^1]);
        return Task.CompletedTask;
    }

    private Task OpenValue()
    {
        if (CurrentRelation != null) return Follow();
        if (_draft != null && Field != "")
        {
            if (_inside.Visible && (!_draft.Contains(Field) || _draft.Get(Field) == null))
                SetAndRefresh(FieldType(Field).Initial());
            if (_draft.Get(Field) is JsonArray or JsonObject) ShowFields([.. _draft.Path, Field], "");
            else _activeEditor.Focus();
        }
        return Task.CompletedTask;
    }

    private async Task Binary(bool import)
    {
        var draft = _draft;
        var key = Field;
        if (draft == null) return;
        if (import)
        {
            var file = await OpenFileDialog.ShowAsync(this, new OpenFileOptions { Title = "Import binary value" });
            if (!file.IsSuccess || string.IsNullOrEmpty(file.Value)) return;
            var bytes = await File.ReadAllBytesAsync(file.Value);
            if (draft == _draft && key == Field) SetAndRefresh(JsonValue.Create(Convert.ToBase64String(bytes)));
        }
        else
        {
            var data = Convert.FromBase64String(draft.Get(key)!.ToString());
            var file = await SaveFileDialog.ShowAsync(this, new SaveFileOptions { SuggestedName = key + ".bin" });
            if (file.IsSuccess && !string.IsNullOrEmpty(file.Value))
            {
                CheckExportPath(file.Value);
                await File.WriteAllBytesAsync(file.Value, data);
            }
        }
    }
}
