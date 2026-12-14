using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void AddInspectorChildren(DesignObject item)
    {
        var selected = item.Instance;
        var submenu = selected is MenuItem && _submenuSelection is { Edges: not null } basis ? basis.Live : null;
        object owner = (object?)submenu ?? selected;
        var children = LiveChildren(owner, submenu is null ? item.Table : Menu.DesignInfo).Where(_document.IsIncluded).ToArray();
        if (children.Length == 0)
        {
            if (owner is Menu or MenuBar)
            {
                CreateInspectorSection(submenu is null ? "Children" : "Submenu items")
                    .Controls.Add(new Label { Text = "No items yet" });
            }
            return;
        }

        var section = CreateInspectorSection(submenu is null ? "Children" : "Submenu items");
        var names = children.Select(InspectorChildName).ToArray();
        var revisions = children.Select(static child => (child as Control)?.ParentRevision).ToArray();
        var duplicates = new HashSet<string>(names.GroupBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Count() > 1).Select(static group => group.Key), StringComparer.OrdinalIgnoreCase);
        var list = new ListView
        {
            Name = "InspectorChildren",
            Size = new SizeF(0, Math.Min(4, children.Length) * _companion.EffectiveTheme.Metrics.RowHeight),
            HorizontalAlignment = Alignment.Stretch,
            Items = ItemSource.FromCount(names.Length, index =>
                duplicates.Contains(names[index]) ? $"{names[index]} ({index + 1})" : names[index]),
        };
        list.SelectionChanged += (_, _) =>
        {
            int index = list.FocusedIndex;
            if (!IsActive || !ReferenceEquals(_selected, selected) || !ReferenceEquals(section.Parent, _properties) ||
                (uint)index >= (uint)children.Length || !list.IsSelected(index)) { return default; }
            if (!TryFinishInspectorDrafts())
            {
                if (!list.IsDisposingOrDisposed) { list.Select(-1); }
                return default;
            }
            if (!ReferenceEquals(_selected, selected) || !ReferenceEquals(section.Parent, _properties)) { return default; }
            var child = children[index];
            if (CanInspectListedChild(selected, owner, child, submenu, revisions[index]))
            {
                Select(child);
                FocusInspectorContent();
            }
            else { list.Select(-1); }
            return default;
        };
        section.Controls.Add(list);
    }

    private bool CanInspectListedChild(object selected, object owner, object child, Menu? submenu, int? revision) =>
        FindOwner(child) is { } position && ReferenceEquals(position.Owner, owner) && IsLivePosition(position) &&
        (child as Control)?.ParentRevision == revision && IsCurrentInspectorChildOwner(owner) &&
        (submenu is null || ReferenceEquals(((MenuItem)selected).Submenu, submenu));

    private bool IsCurrentInspectorChildOwner(object owner) => owner is Menu or MenuBar or MenuItem
        ? IsLiveMenuChildOwner((Control)owner, menuStructure: true) : IsLiveAuthoringOwner(owner);

    private static string InspectorChildName(object child) => child switch
    {
        MenuItem { Text.Length: > 0 } item => item.Text,
        _ => DisplayName(child),
    };

    private void FocusInspectorContent(string? preferred = null)
    {
        if (preferred is not null && _properties.Find<Control>(preferred) is { Enabled: true } action && action.Focus()) { return; }
        if (_properties.Find<TextField>("PropertyText")?.Focus() == true) { return; }
        _ = _controlSelector.Focus();
    }
}
