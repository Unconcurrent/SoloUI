using System.Buffers;
using System.Globalization;
using System.Text;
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
    private static Projection Project(Node node, ControlDescription d, int parent, long order, int position, int count,
        int surface, bool modal, string controlled)
    {
        var bytes = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(bytes))
        {
            json.WriteStartObject();
            json.WriteNumber("id", node.Id);
            json.WriteNumber("parent", parent);
            json.WriteNumber("order", order);
            json.WriteString("domId", DomId(node, surface));
            if (node.Key is { } recordKey) { json.WriteString("identity", $"{parent}:{node.RecordEpoch}:{recordKey}"); }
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
            json.WriteString("text", d.Role is ControlRole.Text or ControlRole.Status ? d.Name :
                d.Role is ControlRole.Edit or ControlRole.ComboBox ? d.Value : "");
            json.WriteString("value", d.Value);
            json.WriteBoolean("password", d.State.HasFlag(ControlDescriptionState.Password));
            json.WriteBoolean("focused", d.State.HasFlag(ControlDescriptionState.Focused));
            json.WriteNumber("focusRank", !d.State.HasFlag(ControlDescriptionState.Focused) ? 0 : node.Key.HasValue ? 2 : 1);
            json.WriteBoolean("focusable", enabled && d.State.HasFlag(ControlDescriptionState.Focusable));
            json.WriteBoolean("visible", d.State.HasFlag(ControlDescriptionState.Visible));
            json.WriteNumber("actions", (int)d.Actions);
            json.WriteStartObject("operations");
            foreach (var action in _actions)
            { if ((d.Actions & action) != 0) { json.WriteNumber(action.ToString(), (int)action); } }
            json.WriteEndObject();
            json.WriteNumber("activate", (int)Activation(d));
            json.WriteNumber("records", d.Records?.Count ?? 0);
            var b = d.Bounds;
            json.WriteNumber("x", b.X); json.WriteNumber("y", b.Y);
            json.WriteNumber("width", Math.Max(0, b.Width)); json.WriteNumber("height", Math.Max(0, b.Height));
            json.WriteEndObject();
        }
        return new(node.Id, Encoding.UTF8.GetString(bytes.WrittenSpan));
    }

    private static readonly ControlAction[] _actions = Enum.GetValues<ControlAction>()
        .Where(action => action != ControlAction.None).ToArray();

    private static string DomId(Node node, int surface) => $"soloui-{surface}-{node.Id}";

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
                json.WriteString("editText", edit.Document.GetText());
                json.WriteString("editRevision", edit.Document.Revision.ToString(CultureInfo.InvariantCulture));
                json.WriteNumber("editAnchor", selection.Anchor);
                json.WriteNumber("editCaret", selection.Caret);
            }
        }
    }

    private static void WriteValue(Utf8JsonWriter json, ControlDescription d)
    {
        if (d.Range is { } range)
        {
            json.WriteString("aria-valuenow", Number(range.Value));
            json.WriteString("aria-valuemin", Number(range.Minimum));
            json.WriteString("aria-valuemax", Number(range.Maximum));
        }
        if (d.Range.HasValue && d.Value is { } value) { json.WriteString("aria-valuetext", value); }
    }

    private static void WriteRelationships(Utf8JsonWriter json, Node node, ControlDescription d, int parent,
        int surface, bool modal, string controlled)
    {
        if (d.PopupRole is { } popupRole) { json.WriteString("aria-haspopup", Role(popupRole)); }
        if (controlled.Length != 0) { json.WriteString("aria-controls", controlled); }
        else if (d.Role == ControlRole.ScrollBar && parent != 0) { json.WriteString("aria-controls", $"soloui-{surface}-{parent}"); }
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

    private static string Serialize(List<Projection> updates, List<int> removed)
    {
        var bytes = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(bytes))
        {
            json.WriteStartObject();
            json.WriteStartArray("removed");
            foreach (int id in removed) { json.WriteNumberValue(id); }
            json.WriteEndArray();
            json.WriteStartArray("updated");
            foreach (var update in updates)
            {
                if (update.Json is { } full) { json.WriteRawValue(full, skipInputValidation: true); continue; }
                var bounds = update.Bounds;
                json.WriteStartArray();
                json.WriteNumberValue(update.Id);
                json.WriteNumberValue(bounds.X);
                json.WriteNumberValue(bounds.Y);
                json.WriteNumberValue(Math.Max(0, bounds.Width));
                json.WriteNumberValue(Math.Max(0, bounds.Height));
                json.WriteEndArray();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(bytes.WrittenSpan);
    }

    private readonly record struct Projection(int Id, string? Json, System.Drawing.RectangleF Bounds = default);
}
