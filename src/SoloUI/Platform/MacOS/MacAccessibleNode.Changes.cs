using SoloUI.Text;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacAccessibleNode
{
    private ControlDescription _last;
    private int _columnRevision;
    private RecordDisclosure? _disclosure;
    private MacRect _frame;
    private bool _enabled;
    // Comparison facts only: unrequested children can change visibility without a tree membership revision.
    private ulong[] _visibleChildren = [];
    private (int Membership, int Order) _children;
    private (object? Source, int Binding, int Version, int Order, int Count, int Selection) _records;

    private void Remember(ControlDescription description, HashSet<MacAccessibleNode>? layouts = null)
    {
        RememberText(description, layouts);
        _last = description;
        _columnRevision = Table?.ColumnRevision ?? 0;
        _disclosure = Disclosure;
        _frame = Frame(description);
        _enabled = Enabled(description);
        _children = Control.DescriptionChildrenRevision;
        RememberChildVisibility();
        var records = description.Records;
        _records = (records?.SourceIdentity, MacAccessibility.Binding(records), records?.Version ?? 0, records?.OrderVersion ?? 0,
            records?.Count ?? 0, records?.SelectionVersion ?? 0);
    }

    internal void Refresh(ControlDescription description, HashSet<MacAccessibleNode> layouts)
    {
        var records = description.Records;
        bool source = !ReferenceEquals(_records.Source, records?.SourceIdentity) ||
            _records.Binding != MacAccessibility.Binding(records) || _records.Version != (records?.Version ?? 0);
        RefreshLayout(description, records, source, layouts);
        if (_last.Name != description.Name) { MacAccessibilityNative.Notify(Handle, "AXTitleChanged"); }
        NotifyValue(description);
        RefreshRelationships(records, layouts);
        if (((_last.State ^ description.State) & ControlDescriptionState.Focused) != 0 &&
            description.State.HasFlag(ControlDescriptionState.Focused))
        { MacAccessibilityNative.Notify(Handle, "AXFocusedUIElementChanged"); }
        NotifyGeometry(description);
        // Container revisions cover unrequested keys; retained rows report their own value transition independently.
        if (IsControl && (source || _records.Selection != (records?.SelectionVersion ?? 0)))
        {
            MacAccessibilityNative.Notify(Handle, description.Role is ControlRole.Table or ControlRole.Tree
                ? "AXSelectedRowsChanged" : "AXSelectedChildrenChanged");
        }
        Remember(description, layouts);
    }

    private void RefreshRelationships(IControlRecords? records, HashSet<MacAccessibleNode> layouts)
    {
        if (records is IControlTable or IControlOutline && records.Count != _records.Count)
        { MacAccessibilityNative.Notify(Handle, "AXRowCountChanged"); }
        if (!IsCell && Table is { } table && _columnRevision != table.ColumnRevision) { layouts.Add(this); }
        if (_disclosure is not { } prior || Disclosure is not { } current) { return; }
        if (prior != current) { layouts.Add(this); }
        if (prior.Expanded != current.Expanded)
        { MacAccessibilityNative.Notify(Handle, current.Expanded ? "AXRowExpanded" : "AXRowCollapsed"); }
    }

    private void RefreshLayout(ControlDescription description, IControlRecords? records, bool source, HashSet<MacAccessibleNode> layouts)
    {
        var other = ControlDescriptionState.Enabled | ControlDescriptionState.Visible | ControlDescriptionState.ReadOnly |
            ControlDescriptionState.Offscreen | ControlDescriptionState.Busy | ControlDescriptionState.MultipleSelection;
        if (_children != Control.DescriptionChildrenRevision || source || _records.Order != (records?.OrderVersion ?? 0) ||
            _records.Count != (records?.Count ?? 0) || _last.Role != description.Role || _last.Actions != description.Actions ||
            ((_last.State ^ description.State) & other) != 0 || _enabled != Enabled(description) ||
            ChildVisibilityChanged()) { layouts.Add(this); }
        if (Exposed(_last) != Exposed(description) && Server.ExistingParent(this) is { } parent) { layouts.Add(parent); }
    }

    private static bool Exposed(ControlDescription description) => description.Role != ControlRole.Decorative &&
        description.State.HasFlag(ControlDescriptionState.Visible);

    private void RememberChildVisibility()
    {
        if (!IsControl) { return; }
        var children = Control.Children;
        int count = (int)(((long)children.Length + 63) / 64);
        if (_visibleChildren.Length != count) { _visibleChildren = new ulong[count]; }
        else { Array.Clear(_visibleChildren); }
        for (int i = 0; i < children.Length; i++)
        { if (VisibleChild(children[i])) { _visibleChildren[i >> 6] |= 1UL << (i & 63); } }
    }

    private bool ChildVisibilityChanged()
    {
        if (!IsControl) { return false; }
        var children = Control.Children;
        if (_visibleChildren.Length != ((long)children.Length + 63) / 64) { return true; }
        for (int i = 0; i < children.Length; i++)
        { if (((_visibleChildren[i >> 6] & (1UL << (i & 63))) != 0) != VisibleChild(children[i])) { return true; } }
        return false;
    }

    private void NotifyValue(ControlDescription description)
    {
        var value = ControlDescriptionState.Checked | ControlDescriptionState.Mixed |
            ControlDescriptionState.Selected | ControlDescriptionState.Expanded;
        if (DescriptionText.ValueOf(_last) != DescriptionText.ValueOf(description) ||
            _last.Range != description.Range || ((_last.State ^ description.State) & value) != 0)
        { MacAccessibilityNative.Notify(Handle, "AXValueChanged"); }
    }

    private void NotifyGeometry(ControlDescription description)
    {
        var frame = Frame(description);
        if (_frame.Origin != frame.Origin) { MacAccessibilityNative.Notify(Handle, "AXMoved"); }
        if (_frame.Size != frame.Size) { MacAccessibilityNative.Notify(Handle, "AXResized"); }
    }
}
