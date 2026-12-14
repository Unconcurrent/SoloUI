using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using Font = SoloUI.Text.Font;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignTable[] _captionTables =
    [
        Button.DesignInfo, Label.DesignInfo, LinkLabel.DesignInfo, ChoiceButton.DesignInfo, GroupBox.DesignInfo,
        MenuItem.DesignInfo, TabPage.DesignInfo, TreeNode.DesignInfo,
    ];

    private void AddPropertyGroups(DesignObject item)
    {
        DesignMember? name = null;
        var groups = new Dictionary<PropertyGroup, List<DesignMember>>();
        for (DesignTable? table = item.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member is not (IDesignValue or IDesignContent { Kind: DesignContentKind.Reference }) ||
                    _hostedMemberFilter?.Invoke(item.Instance, member) == false) { continue; }
                if (IsNameMember(member))
                {
                    name = member;
                    continue;
                }
                var category = GroupOf(table, member);
                if (!groups.TryGetValue(category, out var group)) { groups.Add(category, group = []); }
                group.Add(member);
            }
        }

        AddMenuStructureCommands(item.Instance);
        bool menu = item.Instance is Menu or MenuBar or MenuItem;
        if (menu && _hostedMemberFilter is null) { AddInspectorChildren(item); }
        AddInspectorSection(item, groups, PropertyGroup.Content);
        if (!menu && _hostedMemberFilter is null) { AddInspectorChildren(item); }
        AddSubmenuCommands(item.Instance);
        foreach (var category in Enum.GetValues<PropertyGroup>())
        {
            if (category != PropertyGroup.Content) { AddInspectorSection(item, groups, category); }
        }
        if (_hostedMemberFilter is null) { AddSemanticSizingReadout(item.Instance, groups.ContainsKey(PropertyGroup.Layout)); }
        if (name is IDesignValue named)
        {
            var identity = CreateInspectorSection("Identity");
            AddProperty(item, name, named, identity);
            identity.Controls.Add(new Label
            {
                Text = "Optional control name. Generated C# uses a separate local identifier.",
                Wrapping = Text.TextWrapping.Wrap,
            });
        }
    }

    private void AddInspectorSection(DesignObject item, Dictionary<PropertyGroup, List<DesignMember>> groups, PropertyGroup category)
    {
        if (groups.TryGetValue(category, out var group))
        {
            AddGroupMembers(item, category, group, CreateInspectorSection(category.ToString()));
        }
    }

    private InspectorColumns CreateInspectorSection(string title)
    {
        var section = new InspectorColumns();
        _propertySections.Add(title, section);
        _properties.Controls.Add(section);
        if (_hostedMemberFilter is null) { section.Controls.Add(new Label { Name = "Category" + title, Text = title }); }
        return section;
    }

    private void AddGroupMembers(DesignObject item, PropertyGroup category, List<DesignMember> group, StackPanel section)
    {
        bool layout = category == PropertyGroup.Layout;
        if (layout)
        {
            if (_hostedMemberFilter is null && item.Instance is Control target) { _geometryReadout = new(this, target, section); }
            foreach (var member in group)
            {
                if (IsPrimaryGeometry(member) && member is IDesignValue value) { AddGroupValue(item, member, value, section); }
            }
        }
        bool stockPlacement = _hostedMemberFilter is null && layout && item.Instance is Control && _catalog.UsesStockEdgesEditor;
        if (stockPlacement && item.Instance is Control control)
        {
            _placementInspector = new(this, control, section);
            section.Controls.Add(_placementInspector);
        }
        foreach (var member in group)
        {
            if (layout && IsPrimaryGeometry(member)) { continue; }
            if (stockPlacement && (ReferenceEquals(member, _dockMember) || ReferenceEquals(member, _anchorMember))) { continue; }
            if (member is IDesignValue value) { AddGroupValue(item, member, value, section); }
            else if (member is IDesignContent reference && !TryAddIconReferenceRow(item.Instance, member, section) &&
                     !TryAddContextMenuRow(item.Instance, member, reference, section) &&
                     !TryAddImageSourceRow(item.Instance, member, reference, section))
            {
                AddReference(item, member, reference, section);
            }
        }
    }

    private static bool IsPrimaryGeometry(DesignMember member) =>
        member.Name is nameof(Control.Location) or nameof(Control.Size) && Control.DesignInfo.Members.Contains(member);

    private void AddGroupValue(DesignObject item, DesignMember member, IDesignValue value, StackPanel section)
    {
        if (TryAddThemeRow(item.Instance, member, value, section)) { return; }
        if (TryAddWindowStateRow(item.Instance, member, value, section)) { return; }
        if (TryAddStockBooleanRow(item.Instance, member, value, section)) { return; }
        if (TryAddTableColumnRow(item.Instance, member, value, section)) { return; }
        if (TryAddSplitViewRow(item.Instance, member, value, section)) { return; }
        if (TryAddTabViewRow(item.Instance, member, value, section)) { return; }
        if (TryAddPopupPolicyRow(item.Instance, member, value, section)) { return; }
        if (TryAddVirtualGridRow(item.Instance, member, value, section)) { return; }
        if (_catalog.UsesStockThicknessEditor && item.Instance is Control target && IsThicknessMember(member))
        {
            AddThicknessProperty(target, member, value, section);
        }
        else if (_catalog.UsesStockAlignmentEditor && item.Instance is Control alignmentOwner && IsAlignmentMember(member))
        {
            _alignmentRows.Add(new(this, alignmentOwner, member, value, section));
        }
        else if (_catalog.UsesStockColorEditor && item.Instance is Control colorOwner && IsColorMember(member))
        {
            AddColorProperty(colorOwner, member, value, section);
        }
        else if (_catalog.UsesStockButtonStyleEditor && item.Instance is Button button && ReferenceEquals(member, _styleMember))
        {
            _buttonStyleRow = new(this, button, value, section);
        }
        else if (!TryAddCrossAlignmentRow(item.Instance, member, section) &&
                 !TryAddSpecializedValueRow(item.Instance, member, value, section))
        {
            AddProperty(item, member, value, section);
        }
    }

    private bool TryAddSpecializedValueRow(object owner, DesignMember member, IDesignValue value, StackPanel section) =>
        TryAddOrientationRow(owner, member, value, section) ||
        TryAddNumericRangeRow(owner, member, value, section) ||
        TryAddSliderRangeRow(owner, member, value, section) ||
        TryAddStandaloneScrollBarRow(owner, member, value, section) ||
        TryAddImageSizingRow(owner, member, value, section) ||
        TryAddSelectionBoundaryRow(owner, member, value, section) ||
        TryAddSelectionModeRow(owner, member, value, section) ||
        TryAddCheckBoxStateRow(owner, member, value, section) ||
        TryAddToolTipTextRow(owner, member, value, section) ||
        TryAddChoiceErrorTextRow(owner, member, value, section) ||
        TryAddHostedTextRow(owner, member, value, section) ||
        TryAddComboItemsRow(owner, member, section) ||
        TryAddComboChoiceRow(owner, member, value, section) ||
        TryAddTabIndexRow(owner, member, value, section) ||
        TryAddSpecializedLayoutRow(owner, member, value, section) ||
        TryAddChartConfigurationRow(owner, member, section) ||
        TryAddProgressValueRow(owner, member, value, section) ||
        TryAddDateValueRow(owner, member, section) ||
        TryAddLabelTextLayoutRow(owner, member, section) ||
        TryAddCursorRow(owner, member, value, section) ||
        TryAddIconValueRow(owner, member, section);

    private bool TryAddSpecializedLayoutRow(object owner, DesignMember member, IDesignValue value, StackPanel section) =>
        TryAddVirtualSettingRow(owner, member, value, section) ||
        TryAddTextAreaLinesRow(owner, member, value, section) ||
        TryAddSpacingRow(owner, member, value, section) ||
        TryAddGeometryRow(owner, member, value, section) ||
        TryAddScrollViewRow(owner, member, value, section) ||
        TryAddGridRow(owner, member, value, section) ||
        TryAddGridSeparatorsRow(owner, member, value, section) ||
        TryAddGridCellRow(owner, member, value, section);

    private bool TryAddStockBooleanRow(object owner, DesignMember member, IDesignValue value, StackPanel section) =>
        TryAddToggleStateRow(owner, member, value, section) ||
        TryAddTextAreaBooleanRow(owner, member, value, section) ||
        TryAddPasswordRow(owner, member, value, section) ||
        TryAddHasChildrenRow(owner, member, value, section) ||
        TryAddTextFieldRow(owner, member, value, section) ||
        TryAddRadioCheckedRow(owner, member, section) ||
        TryAddMenuCheckRow(owner, member, value, section) ||
        TryAddVisibleRow(owner, member, value, section) || TryAddAllowDropRow(owner, member, value, section) ||
        TryAddInputEligibilityRow(owner, member, value, section) || TryAddPanelThemeBackgroundRow(owner, member, value, section) ||
        TryAddProgressModeRow(owner, member, value, section);

    private static bool IsNameMember(DesignMember member) =>
        member.Name == nameof(Control.Name) && Control.DesignInfo.Members.Contains(member);

    private static bool IsDocumentText(DesignMember member) =>
        member.Name == nameof(TextField.Text) && TextField.DesignInfo.Members.Contains(member);

    private static bool IsFirstTextFamilyMember(DesignMember member) => IsNameMember(member) || IsDocumentText(member) ||
        (member.Name == nameof(Button.Text) && _captionTables.Any(table => table.Members.Contains(member))) ||
        (member.Name == nameof(Window.Title) && Window.DesignInfo.Members.Contains(member));

    private static bool IsLiveTextMember(object instance, DesignMember member) =>
        IsFirstTextFamilyMember(member) && (!IsDocumentText(member) || instance is TextBox or TextArea);

    private static PropertyGroup GroupOf(DesignTable table, DesignMember member)
    {
        if (member is IDesignContent) { return PropertyGroup.References; }
        var type = ((IDesignValue)member).ValueType;
        if (type == typeof(Font) || type == typeof(Color) || type == typeof(Icon) || type == typeof(Theme) ||
            type == typeof(Cursor) || type == typeof(ButtonStyle) || member.Name == nameof(Control.Visible))
        {
            return PropertyGroup.Appearance;
        }
        return member.Name switch
        {
            nameof(Control.Location) or nameof(Control.Size) or nameof(Control.MinimumSize) or nameof(Control.MaximumSize) or
            nameof(Control.Dock) or nameof(Control.Anchor) or nameof(Control.Margin) or nameof(Control.Padding) or
            nameof(Control.HorizontalAlignment) or nameof(Control.VerticalAlignment) or nameof(StackPanel.Orientation) or
            nameof(StackPanel.Spacing) or nameof(Grid.RowHeights) or nameof(Grid.ColumnWidths) or nameof(Grid.Columns) or
            nameof(GridCell<Control>.Row) or
            nameof(GridCell<Control>.Column) or nameof(GridCell<Control>.RowSpan) or nameof(GridCell<Control>.ColumnSpan) =>
                PropertyGroup.Layout,
            nameof(Control.ToolTipText) => PropertyGroup.Behavior,
            _ => ReferenceEquals(table, Control.DesignInfo) ? PropertyGroup.Behavior : PropertyGroup.Content,
        };
    }

    private enum PropertyGroup { Content, Layout, Appearance, Behavior, References }
}
