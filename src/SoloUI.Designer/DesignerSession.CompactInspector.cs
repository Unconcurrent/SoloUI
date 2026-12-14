using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly Label _scrollDecision = new()
    {
        Name = "InspectorScrollCopy",
        Wrapping = Text.TextWrapping.Wrap,
        Visible = false,
    };
    private readonly ComboBox _controlSelector = new() { Name = "InspectorControlSelector", HorizontalAlignment = Alignment.Stretch };
    private readonly List<object> _selectorObjects = [];
    private bool _syncingInspectorSelector;
    private readonly Dictionary<string, StackPanel> _propertySections = [];
    private readonly ComboBox _sectionSelector = new()
    {
        Name = "InspectorSectionSelector",
        Placeholder = "Sections",
        ToolTipText = "Jump to a property section",
        HorizontalAlignment = Alignment.Stretch,
    };
    private readonly Button _actionsButton = new() { Name = "InspectorActions", Text = "Actions", Style = ButtonStyle.Secondary };
    private StackPanel? _structureCommands;
    private object? _actionsSelection;
    private int? _actionsAttachment;

    private StackPanel BuildInspectorHeader()
    {
        _selectionLabel.Name = "InspectorSelectionContext";
        _selectionLabel.Padding = Thickness.Zero;
        _selectionLabel.VerticalAlignment = Alignment.Center;
        _selectionLabel.Trimming = Text.TextTrimming.CharacterEllipsis;
        _controlSelector.SelectionChanged += (_, _) =>
        {
            int index = _controlSelector.SelectedIndex;
            if (!_syncingInspectorSelector && IsActive && (uint)index < (uint)_selectorObjects.Count &&
                _selectorObjects[index] is { } value && !ReferenceEquals(value, _selected))
            {
                if (!SelectFromUser(value)) { SyncInspectorSelection(); }
            }
            return default;
        };
        _sectionSelector.ChoiceInvoked = section =>
        {
            if (IsActive) { JumpToSection(section); }
        };
        var context = new Grid
        {
            Columns = 2,
            ColumnWidths = [GridLength.Share(), GridLength.Fixed(116)],
            HorizontalAlignment = Alignment.Stretch,
            Controls = [_selectionLabel, _sectionSelector],
        };
        return new StackPanel { Dock = Edges.Top, Controls = [_controlSelector, context, _scrollDecision] };
    }

    private void JumpToSection(string section)
    {
        if (section == "Top") { _propertyView.ScrollOffset = System.Drawing.PointF.Empty; }
        else if (_propertySections.TryGetValue(section, out var group))
        {
            _propertyView.ScrollOffset = new System.Drawing.PointF(0, group.Bounds.Top);
        }
    }

    private void RefreshInspectorSections()
    {
        _sectionSelector.SelectedIndex = -1;
        _sectionSelector.Items = ["Top", .. _propertySections.Keys];
        _sectionSelector.Enabled = _propertySections.Count != 0;
    }

    private void RefreshInspectorSelector()
    {
        _selectorObjects.Clear();
        var entries = new List<string>();
        foreach (var root in _tree.Nodes) { AddSelectorChoices(root, entries, string.Empty); }
        _syncingInspectorSelector = true;
        try
        {
            _controlSelector.Items = entries;
            SyncInspectorSelection();
        }
        finally { _syncingInspectorSelector = false; }
    }

    private void AddSelectorChoices(TreeNode node, List<string> entries, string path)
    {
        if (!_treeObjects.TryGetValue(node, out var instance)) { return; }
        string leaf = SelectorLeaf(node);
        _selectorObjects.Add(instance);
        entries.Add(path.Length == 0 ? leaf : leaf + " / " + path);
        string childPath = path.Length == 0 ? leaf : path + " / " + leaf;
        foreach (var child in node.Children) { AddSelectorChoices(child, entries, childPath); }
    }

    private static string SelectorLeaf(TreeNode node)
    {
        string name = node.Text;
        if (node.Parent is not { } parent) { return name; }
        int ordinal = 0;
        int matches = 0;
        foreach (var sibling in parent.Children)
        {
            if (!string.Equals(sibling.Text, name, StringComparison.OrdinalIgnoreCase)) { continue; }
            matches++;
            if (ReferenceEquals(sibling, node)) { ordinal = matches; }
        }
        return matches < 2 ? name : $"{name} #{ordinal}";
    }

    private bool _scrollDecisionQueued;

    private void QueueScrollDecision()
    {
        if (_scrollDecisionQueued || !IsActive) { return; }
        _scrollDecisionQueued = true;
        _showing.Application.Dispatcher.Post(SyncScrollDecision);
    }

    private void SyncScrollDecision()
    {
        _scrollDecisionQueued = false;
        if (!IsActive) { return; }
        string? decision = null;
        for (var control = _selected as Control; control is not null && decision is null; control = control.Parent)
        {
            decision = control.DescribeScrollCopy();
        }
        _scrollDecision.Text = decision ?? string.Empty;
        _scrollDecision.Visible = decision is not null;
    }

    private void SyncInspectorSelection()
    {
        var selected = _selected;
        int index = _selectorObjects.FindIndex(candidate => ReferenceEquals(candidate, selected));
        _controlSelector.SelectedIndex = index;
        SyncScrollDecision();
        if (selected is null) { _selectionLabel.Text = string.Empty; return; }

        var ancestry = new Stack<string>();
        var node = _objectNodes.GetValueOrDefault(selected);
        for (var parent = node?.Parent; parent is not null; parent = parent.Parent) { ancestry.Push(SelectorLeaf(parent)); }
        _selectionLabel.Text = _group.Length > 0 ? $"{_group.Length} selected · Primary: {DisplayName(selected)}" :
            ancestry.Count > 0 ? string.Join(" / ", ancestry) :
            selected is Window ? "Window properties" : "Properties";
        _selectionLabel.ToolTipText = _selectionLabel.Text;
    }

    private static void AddInspectorPropertyRow(StackPanel section, string name, Control editor, Control actions)
    {
        if (section is InspectorColumns columns)
        {
            columns.AddRow(name, editor, actions);
            return;
        }
        section.Controls.Add(new Label { Text = name });
        section.Controls.Add(editor);
        section.Controls.Add(actions);
    }

    private void PrepareInspectorActions(StackPanel footer)
    {
        var commands = BuildStructureCommands();
        _structureCommands = commands;
        commands.Dock = Edges.Bottom;
        commands.Visible = false;
        var outline = new Button { Text = "Outline", Style = ButtonStyle.Ghost };
        outline.Click += (_, _) =>
        {
            if (CanUseInspectorActions())
            {
                _tree.Visible = !_tree.Visible;
                CloseInspectorActions();
            }
            return default;
        };
        commands.Controls.Add(outline);
        var pdf = new Button { Name = "ExportPdf", Text = "Export PDF", Style = ButtonStyle.Ghost };
        pdf.Click += (_, _) => RunInspectorAction(ShowPdfExportAsync);
        commands.Controls.Add(pdf);
        footer.Controls.Add(_actionsButton);
        _actionsButton.Click += (_, _) =>
        {
            if (commands.Visible) { CloseInspectorActions(); }
            else
            {
                _actionsSelection = _selected;
                _actionsAttachment = (_selected as Control)?.Attachment;
                commands.Visible = true;
            }
            return default;
        };
    }

    private bool CanUseInspectorActions() => IsActive && _structureCommands is { Visible: true }
        && ReferenceEquals(_selected, _actionsSelection) && (_selected as Control)?.Attachment == _actionsAttachment;

    private ValueTask RunInspectorAction(Func<ValueTask> action)
    {
        if (CanUseInspectorActions()) { return action(); }
        CloseInspectorActions();
        return default;
    }

    private void CloseInspectorActions()
    {
        if (_structureCommands is not { Visible: true } commands) { return; }
        if (_companion.FocusedControl is { } focused && IsDescendantOf(focused, commands)) { _ = _actionsButton.Focus(); }
        commands.Visible = false;
        _actionsSelection = null;
        _actionsAttachment = null;
    }

    private static bool IsDescendantOf(Control control, Control parent)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, parent)) { return true; }
        }
        return false;
    }
}
