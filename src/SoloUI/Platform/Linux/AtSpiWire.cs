using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static partial class AtSpiWire
{
    internal const string Accessible = "org.a11y.atspi.Accessible";
    internal const string Application = "org.a11y.atspi.Application";
    internal const string Component = "org.a11y.atspi.Component";
    internal const string Action = "org.a11y.atspi.Action";
    internal const string Selection = "org.a11y.atspi.Selection";
    internal const string Text = "org.a11y.atspi.Text";
    internal const string EditableText = "org.a11y.atspi.EditableText";
    internal const string Value = "org.a11y.atspi.Value";
    internal const string Cache = "org.a11y.atspi.Cache";
    internal const string Properties = "org.freedesktop.DBus.Properties";
    internal const int SelectionLimit = 20;
    internal const int ChildrenLimit = 256;

    internal static string Clean(string text) => text.Replace('\0', '\uFFFD');

    internal static bool Empty(ref DbusWriter writer, ReadOnlySpan<byte> type)
        => writer.Open('a', type, out var array) && writer.Close(ref array);

    internal static bool Reference(ref DbusWriter writer, string bus, string path)
    {
        if (!writer.Open('r', [], out var reference)) { return false; }
        try { return reference.String(bus) && reference.ObjectPath(path) && writer.Close(ref reference); }
        finally { if (reference.IsOpen) { writer.Abandon(ref reference); } }
    }

    internal static bool Rectangle(ref DbusWriter writer, Rectangle bounds)
    {
        if (!writer.Open('r', [], out var value)) { return false; }
        try
        {
            return value.Int32(bounds.X) && value.Int32(bounds.Y) && value.Int32(bounds.Width) && value.Int32(bounds.Height) &&
                writer.Close(ref value);
        }
        finally { if (value.IsOpen) { writer.Abandon(ref value); } }
    }

    internal static (uint Id, string Name) Role(ControlRole role) => role switch
    {
        ControlRole.Group => (20, "filler"),
        ControlRole.Text => (116, "static"),
        ControlRole.Image => (27, "image"),
        ControlRole.Button => (43, "push button"),
        ControlRole.CheckBox => (7, "check box"),
        ControlRole.RadioButton => (44, "radio button"),
        ControlRole.Edit => (79, "entry"),
        ControlRole.ComboBox => (11, "combo box"),
        ControlRole.List => (31, "list"),
        ControlRole.Table => (55, "table"),
        ControlRole.Tree => (65, "tree"),
        ControlRole.ListItem => (32, "list item"),
        ControlRole.Row => (90, "table row"),
        ControlRole.Cell => (56, "table cell"),
        ControlRole.TreeItem => (91, "tree item"),
        ControlRole.Slider => (51, "slider"),
        ControlRole.SpinButton => (52, "spin button"),
        ControlRole.Progress => (42, "progress bar"),
        ControlRole.ScrollBar => (48, "scroll bar"),
        ControlRole.TabList => (38, "page tab list"),
        ControlRole.Tab => (37, "page tab"),
        ControlRole.Menu => (33, "menu"),
        ControlRole.MenuItem => (35, "menu item"),
        ControlRole.Window => (23, "frame"),
        ControlRole.Dialog => (16, "dialog"),
        ControlRole.ToolBar => (63, "tool bar"),
        ControlRole.Status => (54, "status bar"),
        ControlRole.Separator => (50, "separator"),
        ControlRole.Document => (82, "document frame"),
        ControlRole.Link => (88, "link"),
        ControlRole.ToolTip => (64, "tool tip"),
        ControlRole.Calendar => (5, "calendar"),
        _ => (0, "invalid"),
    };

    internal static (uint Id, string Name) Role(ControlDescription description) =>
        description.State.HasFlag(ControlDescriptionState.Password) ? (40, "password text") : Role(description.Role);

    internal static ulong State(in ControlDescription description)
    {
        var state = description.State;
        ulong bits = 0;
        if (state.HasFlag(ControlDescriptionState.Enabled)) { bits |= (1UL << 8) | (1UL << 24); }
        if (state.HasFlag(ControlDescriptionState.Visible)) { bits |= 1UL << 30; }
        if (state.HasFlag(ControlDescriptionState.Visible) && !state.HasFlag(ControlDescriptionState.Offscreen)) { bits |= 1UL << 25; }
        if (state.HasFlag(ControlDescriptionState.Focusable)) { bits |= 1UL << 11; }
        if (state.HasFlag(ControlDescriptionState.Focused)) { bits |= 1UL << 12; }
        if (state.HasFlag(ControlDescriptionState.Busy)) { bits |= 1UL << 3; }
        if (state.HasFlag(ControlDescriptionState.Checked)) { bits |= 1UL << 4; }
        if (state.HasFlag(ControlDescriptionState.Mixed)) { bits |= 1UL << 32; }
        if (state.HasFlag(ControlDescriptionState.Selected)) { bits |= 1UL << 23; }
        if (state.HasFlag(ControlDescriptionState.Expanded)) { bits |= 1UL << 10; }
        if ((description.Actions & (ControlAction.Expand | ControlAction.Collapse)) != 0) { bits |= 1UL << 9; }
        if (state.HasFlag(ControlDescriptionState.MultipleSelection)) { bits |= 1UL << 18; }
        if (state.HasFlag(ControlDescriptionState.ReadOnly)) { bits |= 1UL << 43; }
        if (description.Actions.HasFlag(ControlAction.Select)) { bits |= 1UL << 22; }
        if (description.Actions.HasFlag(ControlAction.SetValue) && !state.HasFlag(ControlDescriptionState.ReadOnly)) { bits |= 1UL << 7; }
        if (description.Records is not null) { bits |= 1UL << 31; }
        return bits;
    }

    internal static bool States(ref DbusWriter writer, ulong bits)
    {
        if (!writer.Open('a', "u\0"u8, out var array)) { return false; }
        try { return array.UInt32((uint)bits) && array.UInt32((uint)(bits >> 32)) && writer.Close(ref array); }
        finally { if (array.IsOpen) { writer.Abandon(ref array); } }
    }

    internal static IEnumerable<string> Interfaces(ControlDescription description, bool application = false)
    {
        yield return Accessible;
        if (application) { yield return Application; yield break; }
        yield return Component;
        if ((description.Actions & ~ControlAction.SetValue) != 0) { yield return Action; }
        if (description.Records is not null) { yield return Selection; }
        if (description.Range is not null) { yield return Value; }
        if (description.Value is not null || description.Role == ControlRole.Text) { yield return Text; }
        if (description.Actions.HasFlag(ControlAction.SetValue) && description.Range is null) { yield return EditableText; }
    }

    internal static bool Strings(ref DbusWriter writer, IEnumerable<string> values)
    {
        if (!writer.Open('a', "s\0"u8, out var array)) { return false; }
        try
        {
            foreach (string value in values) { if (!array.String(value)) { return false; } }
            return writer.Close(ref array);
        }
        finally { if (array.IsOpen) { writer.Abandon(ref array); } }
    }

    private static readonly (ControlAction Action, string Name)[] _actions =
    [
        (ControlAction.Invoke, "click"), (ControlAction.Toggle, "toggle"),
        (ControlAction.Select, "select"), (ControlAction.AddSelection, "add selection"),
        (ControlAction.RemoveSelection, "remove selection"), (ControlAction.Expand, "expand"),
        (ControlAction.Collapse, "collapse"), (ControlAction.ScrollIntoView, "scroll into view"),
        (ControlAction.Increment, "increment"), (ControlAction.Decrement, "decrement"), (ControlAction.Focus, "focus"),
    ];

    internal static int ActionCount(ControlAction supported)
    {
        int count = 0;
        foreach (var entry in _actions) { if ((supported & entry.Action) != 0) { count++; } }
        return count;
    }

    internal static (ControlAction Action, string Name) ActionAt(ControlAction supported, int index)
    {
        if (index < 0) { return default; }
        foreach (var entry in _actions) { if ((supported & entry.Action) != 0 && index-- == 0) { return entry; } }
        return default;
    }
}
