using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace SoloUI.Platform.Browser;

internal sealed partial class BrowserDescriptions
{
    // WAI-ARIA 1.2 sections 5 and 6: roles and supported states belong at this translation boundary.
    private static readonly string[] _roles =
    [
        "presentation", "group", "paragraph", "img", "button", "checkbox", "radio", "textbox", "combobox",
        "listbox", "grid", "tree", "option", "row", "gridcell", "treeitem", "slider", "spinbutton", "progressbar",
        "scrollbar", "tablist", "tab", "menu", "menuitem", "region", "dialog", "toolbar", "status", "separator",
        "document", "link", "tooltip", "dialog",
    ];
    private static readonly ControlAction[] _activationActions = [ControlAction.Toggle, ControlAction.Select, ControlAction.Invoke];

    private static string Role(ControlRole role) => (uint)role < _roles.Length ? _roles[(int)role] : "group";
    private void Project(Node node, ControlDescription d, int parent, long order, int position, int count,
        int surface, bool modal, string controlled)
    {
        var json = Writer();
        json.WriteStartObject();
        json.WriteNumber("id", node.Id);
        json.WriteNumber("parent", parent);
        json.WriteNumber("order", order);
        json.WriteString("domId", DomId(node, surface));
        if (node.Key is { } recordKey)
        {
            json.WriteString("identity", string.Create(CultureInfo.InvariantCulture, $"{parent}:{node.RecordEpoch}:{recordKey}"));
        }
        json.WriteStartObject("attributes");
        json.WriteString("role", Role(d.Role));
        if (d.Role is not (ControlRole.Decorative or ControlRole.Text)) { json.WriteString("aria-label", d.Name); }
        json.WriteString("data-control-name", node.Control.Name ?? "");
        if (node.Key is { } key) { json.WriteString("data-record-key", key.ToString(CultureInfo.InvariantCulture)); }
        bool enabled = d.State.HasFlag(ControlDescriptionState.Enabled);
        json.WriteString("aria-disabled", enabled ? "false" : "true");
        json.WriteString("aria-busy", d.State.HasFlag(ControlDescriptionState.Busy) ? "true" : "false");
        if (!d.State.HasFlag(ControlDescriptionState.Visible)) { json.WriteString("aria-hidden", "true"); }
        WriteRoleStates(json, d);
        WriteRelationships(json, node, d, parent, surface, modal, controlled);
        if (position >= 0)
        {
            json.WriteString(d.Role == ControlRole.Row ? "aria-rowindex" : "aria-posinset", Number(position + 1));
            if (d.Role != ControlRole.Row) { json.WriteString("aria-setsize", Number(count)); }
        }
        if (d.Role == ControlRole.Table && d.Records is { } table) { json.WriteString("aria-rowcount", Number(table.Count)); }
        WriteValue(json, d);
        json.WriteEndObject();
        WriteEditor(json, node, d);
        if (d.TextDocument is { } document) { WriteDocument(json, node, d, document); }
        else
        {
            // A committed value can differ from the draft at the same edit revision.
            // Only a published document slice can be reused by keepText.
            node.TextStart = -1;
            json.WriteString("text", d.Role is ControlRole.Text or ControlRole.Status ? d.Name :
                d.Role is ControlRole.Edit or ControlRole.ComboBox ? d.Value : "");
            WriteValueText(json, "value", d);
        }
        json.WriteBoolean("password", d.State.HasFlag(ControlDescriptionState.Password));
        json.WriteBoolean("focused", d.State.HasFlag(ControlDescriptionState.Focused));
        json.WriteNumber("focusRank", !d.State.HasFlag(ControlDescriptionState.Focused) ? 0 : node.Key.HasValue ? 2 : 1);
        json.WriteBoolean("focusable", enabled && d.State.HasFlag(ControlDescriptionState.Focusable));
        json.WriteBoolean("visible", d.State.HasFlag(ControlDescriptionState.Visible));
        json.WriteNumber("actions", (int)d.Actions);
        json.WriteStartObject("operations");
        foreach (var (action, name) in _actions)
        { if ((d.Actions & action) != 0) { json.WriteNumber(name, (int)action); } }
        json.WriteEndObject();
        json.WriteNumber("activate", (int)Activation(d));
        json.WriteNumber("records", d.Records?.Count ?? 0);
        var b = d.Bounds;
        json.WriteNumber("x", b.X); json.WriteNumber("y", b.Y);
        json.WriteNumber("width", Math.Max(0, b.Width)); json.WriteNumber("height", Math.Max(0, b.Height));
        json.WriteEndObject();
    }

    private static readonly (ControlAction Action, string Name)[] _actions = Enum.GetValues<ControlAction>()
        .Where(action => action != ControlAction.None).Select(action => (action, action.ToString())).ToArray();

    private static string DomId(Node node, int surface) => node.DomId ??=
        string.Create(CultureInfo.InvariantCulture, $"soloui-{surface}-{node.Id}");

    private static void WriteEditor(Utf8JsonWriter json, Node node, ControlDescription d)
    {
        bool editor = d.Role == ControlRole.Edit ||
            d.Role == ControlRole.ComboBox || d.Role == ControlRole.SpinButton && (d.Actions & ControlAction.SetValue) != 0;
        json.WriteBoolean("editor", editor);
        json.WriteBoolean("nativeValue", d.Role == ControlRole.ComboBox);
        if (!editor) { return; }
        json.WriteStartObject("editorHostAttributes");
        json.WriteString("role", "group");
        json.WriteString("aria-label", d.Name);
        json.WriteString("data-control-name", node.Control.Name ?? "");
        json.WriteEndObject();
        if (d.State.HasFlag(ControlDescriptionState.Focused) && !d.State.HasFlag(ControlDescriptionState.Password))
        {
            var edit = node.Control.GetCapability<Text.Edit>();
            if (edit is { Password: false, Selection: { } selection })
            {
                if (d.TextDocument != edit.Document) { json.WriteString("editText", edit.Document.GetText()); }
                json.WriteString("editRevision", edit.Document.Revision.ToString(CultureInfo.InvariantCulture));
                json.WriteNumber("editAnchor", selection.Anchor);
                json.WriteNumber("editCaret", selection.Caret);
            }
        }
    }

    private static void WriteDocument(Utf8JsonWriter json, Node node, ControlDescription d, Text.TextDocument document)
    {
        // The native IME endpoint needs context at the caret. Selection and clipboard
        // ownership stay with the document even when the other end is outside this slice.
        // Leave room for the native draft while a burst of input is in progress.
        const int capacity = 1920;
        var edit = d.State.HasFlag(ControlDescriptionState.Focused) ? node.Control.GetCapability<Text.Edit>() : null;
        int caret = edit?.Selection?.Caret ?? 0;
        using var read = document.Read();
        int start = Math.Clamp(caret - (capacity / 2), 0, Math.Max(0, read.Length - capacity));
        int end = Math.Min(read.Length - start, capacity) + start;
        if (Splits(document, start)) { start++; }
        if (Splits(document, end)) { end--; }
        json.WriteNumber("editOffset", start);
        json.WriteNumber("documentLength", read.Length);
        if (node.State is { } prior && prior.Document == document && prior.Revision == document.Revision &&
            node.TextStart == start)
        {
            json.WriteBoolean("keepText", true);
            return;
        }
        node.TextStart = start;
        json.WriteString("document", document.Range(start, end - start, ref node.TextScratch));

        static bool Splits(Text.TextDocument text, int index) => index > 0 && index < text.Length &&
            (char.IsSurrogatePair(text.At(index - 1), text.At(index)) || (text.At(index - 1) == '\r' && text.At(index) == '\n'));
    }

    private static void WriteValue(Utf8JsonWriter json, ControlDescription d)
    {
        if (d.Range is { } range)
        {
            WriteNumberText(json, "aria-valuenow", range.Value);
            WriteNumberText(json, "aria-valuemin", range.Minimum);
            WriteNumberText(json, "aria-valuemax", range.Maximum);
        }
        if (d.Range.HasValue && (d.SingleValue.HasValue || d.DoubleValue.HasValue || d.TextValue is not null))
        { WriteValueText(json, "aria-valuetext", d); }
    }

    private static void WriteValueText(Utf8JsonWriter json, string name, in ControlDescription d)
    {
        if (d.DoubleValue is { } precise) { WriteNumberText(json, name, precise); }
        else if (d.SingleValue is { } number) { WriteNumberText(json, name, number); }
        else { json.WriteString(name, d.TextValue); }
    }

    private static void WriteNumberText<T>(Utf8JsonWriter json, string name, T value) where T : IUtf8SpanFormattable
    {
        Span<byte> text = stackalloc byte[32];
        if (!value.TryFormat(text, out int length, default, CultureInfo.InvariantCulture))
        { throw new InvalidOperationException("A round-trip number did not fit its buffer."); }
        json.WriteString(name, text[..length]);
    }

    private void WriteRelationships(Utf8JsonWriter json, Node node, ControlDescription d, int parent,
        int surface, bool modal, string controlled)
    {
        if (d.PopupRole is { } popupRole) { json.WriteString("aria-haspopup", Role(popupRole)); }
        if (controlled.Length != 0) { json.WriteString("aria-controls", controlled); }
        else if (d.Role == ControlRole.ScrollBar && parent != 0) { json.WriteString("aria-controls", DomId(_nodes[parent], surface)); }
        if (parent == 0 && modal) { json.WriteString("aria-modal", "true"); }
        if (d.Records?.FocusedKey is { } key && node.Records.TryGetValue(key, out var row))
        { json.WriteString("aria-activedescendant", DomId(row, surface)); }
    }

    private static ControlAction Activation(ControlDescription d)
    {
        foreach (var action in _activationActions)
        { if ((d.Actions & action) != 0) { return action; } }
        return d.State.HasFlag(ControlDescriptionState.Expanded) && (d.Actions & ControlAction.Collapse) != 0 ? ControlAction.Collapse :
            (d.Actions & ControlAction.Expand) != 0 ? ControlAction.Expand :
            (d.Actions & ControlAction.Collapse) != 0 ? ControlAction.Collapse : ControlAction.None;
    }

    private static void WriteRoleStates(Utf8JsonWriter json, ControlDescription d)
    {
        if (d.Role is ControlRole.CheckBox or ControlRole.RadioButton)
        {
            json.WriteString("aria-checked", d.State.HasFlag(ControlDescriptionState.Mixed) ? "mixed" :
                d.State.HasFlag(ControlDescriptionState.Checked) ? "true" : "false");
        }
        if (d.Role == ControlRole.Button && (d.Actions & ControlAction.Toggle) != 0)
        { json.WriteString("aria-pressed", d.State.HasFlag(ControlDescriptionState.Checked) ? "true" : "false"); }
        if (d.Role is ControlRole.ListItem or ControlRole.Row or ControlRole.TreeItem or ControlRole.Tab)
        { json.WriteString("aria-selected", d.State.HasFlag(ControlDescriptionState.Selected) ? "true" : "false"); }
        if (d.Role is ControlRole.List or ControlRole.Table or ControlRole.Tree or ControlRole.TabList)
        { json.WriteString("aria-multiselectable", d.State.HasFlag(ControlDescriptionState.MultipleSelection) ? "true" : "false"); }
        if ((d.Actions & (ControlAction.Expand | ControlAction.Collapse)) != 0)
        { json.WriteString("aria-expanded", d.State.HasFlag(ControlDescriptionState.Expanded) ? "true" : "false"); }
        if (d.Role is ControlRole.Edit or ControlRole.SpinButton or ControlRole.Table)
        { json.WriteString("aria-readonly", d.State.HasFlag(ControlDescriptionState.ReadOnly) ? "true" : "false"); }
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private readonly ArrayBufferWriter<byte> _bytes = new();
    private readonly Utf8JsonWriter _json;
    private bool _writing;

    private void BeginChanges()
    {
        _writing = false;
        _bytes.ResetWrittenCount();
        _json.Reset(_bytes);
    }

    private Utf8JsonWriter Writer()
    {
        if (!_writing)
        {
            _json.WriteStartObject();
            _json.WriteStartArray("updated");
            _writing = true;
        }
        return _json;
    }

    private void WriteIdentityChanges(int id, in ProjectionState prior, in ProjectionState current)
    {
        var json = Writer();
        json.WriteStartObject();
        json.WriteNumber("change", id);
        if (prior.Name != current.Name) { json.WriteString("name", current.Name); }
        if (prior.Order != current.Order) { json.WriteNumber("order", current.Order); }
        json.WriteEndObject();
    }

    private void WriteBounds(int id, System.Drawing.RectangleF bounds)
    {
        var json = Writer();
        json.WriteStartArray();
        json.WriteNumberValue(id);
        json.WriteNumberValue(bounds.X);
        json.WriteNumberValue(bounds.Y);
        json.WriteNumberValue(Math.Max(0, bounds.Width));
        json.WriteNumberValue(Math.Max(0, bounds.Height));
        json.WriteEndArray();
    }

    private unsafe void SendChanges(List<int> removed)
    {
        if (!_writing && removed.Count == 0) { return; }
        var json = Writer();
        json.WriteEndArray();
        json.WriteStartArray("removed");
        foreach (int id in removed) { json.WriteNumberValue(id); }
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
        // The bridge decodes synchronously before updating any DOM nodes.
        fixed (byte* address = _bytes.WrittenSpan)
        { BrowserInterop.Descriptions(_surface.Id, (nint)address, _bytes.WrittenCount); }
    }
}
