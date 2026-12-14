using System.Drawing;

namespace SoloUI.Platform.Linux;

internal sealed partial class AtSpiNode
{
    private ControlDescription _last;
    private (int Membership, int Order) _children;
    private object? _source;
    private int _order;
    private int _selection;
    private int _count;
    private int _childCount;
    private Rectangle _bounds;
    private Rectangle? _screenBounds;
    private long[]? _selected;
    private int _selectedCount;

    internal string? PreviousParent { get; private set; }
    internal int PreviousIndex { get; private set; }

    internal void RememberParent(string? parent, int index) { PreviousParent = parent; PreviousIndex = index; }

    internal void Remember()
    {
        _last = Describe();
        _bounds = Bounds(1);
        _screenBounds = ScreenBounds(_last);
        _children = control.DescriptionChildrenRevision;
        _childCount = ChildCount();
        var records = Key.HasValue ? null : _last.Records;
        RememberRecords(records);
        PreviousParent = Parent()?.Path;
        PreviousIndex = IndexInParent();
    }

    private void RememberRecords(IControlRecords? records)
    {
        _source = records?.SourceIdentity;
        _order = records?.OrderVersion ?? 0;
        _selection = records?.SelectionVersion ?? 0;
        _count = records?.Count ?? 0;
        _selectedCount = records?.SelectedCount ?? 0;
        if (records is not null)
        {
            _selected ??= new long[AtSpiWire.SelectionLimit];
            if (_selectedCount <= AtSpiWire.SelectionLimit)
            { _ = records.ReadSelectedKeys(_selected.AsSpan(0, _selectedCount)); }
        }
    }

    internal void Refresh(bool nativeGeometryChanged)
    {
        var current = Describe();
        if (_last.Name != current.Name) { server.NameChanged(this, current.Name); }
        if (_last.Value != current.Value || _last.Range?.Value != current.Range?.Value) { server.ValueChanged(this, current); }
        if (AtSpiWire.Role(_last).Id != AtSpiWire.Role(current).Id) { server.RoleChanged(this, current); }
        RefreshBounds(current, nativeGeometryChanged);
        var records = Key.HasValue ? null : current.Records;
        bool sourceChanged = !ReferenceEquals(_source, records?.SourceIdentity);
        int childCount = ChildCount();
        if (Key is null && (_children != control.DescriptionChildrenRevision || _childCount != childCount || sourceChanged ||
            _order != (records?.OrderVersion ?? 0) || _count != (records?.Count ?? 0))) { server.StructureChanged(this); }
        if (records is not null && (sourceChanged || _selection != records.SelectionVersion)) { RefreshSelection(records, sourceChanged); }
        RefreshState(current);
        _last = current;
        _children = control.DescriptionChildrenRevision;
        _childCount = childCount;
        RememberRecords(records);
        PreviousParent = Parent()?.Path;
        PreviousIndex = IndexInParent();
    }

    private void RefreshBounds(ControlDescription current, bool nativeGeometryChanged)
    {
        var bounds = Bounds(1);
        if (!nativeGeometryChanged && _bounds == bounds) { return; }
        var screen = ScreenBounds(current);
        if (_bounds != bounds || _screenBounds != screen)
        {
            if (screen is { } physical) { server.BoundsChanged(this, physical); }
            else { server.VisibleDataChanged(this); }
        }
        _bounds = bounds;
        _screenBounds = screen;
    }

    private void RefreshState(ControlDescription current)
    {
        ulong previous = AtSpiWire.State(_last);
        ulong next = AtSpiWire.State(current);
        foreach (var (bit, name) in _states)
        {
            bool before = (previous & (1UL << bit)) != 0;
            bool after = (next & (1UL << bit)) != 0;
            if (before == after) { continue; }
            if (bit == 23 && Key.HasValue &&
                control.Describe().Records is { } records && server.SelectionDelivered(control, records)) { continue; }
            server.StateChanged(this, name, after);
        }
    }

    private static readonly (int Bit, string Name)[] _states =
    [
        (8, "enabled"), (24, "sensitive"), (30, "visible"), (25, "showing"), (12, "focused"), (11, "focusable"),
        (3, "busy"), (43, "read-only"), (4, "checked"), (32, "indeterminate"), (23, "selected"),
        (10, "expanded"), (9, "expandable"), (18, "multiselectable"), (22, "selectable"), (7, "editable"),
    ];

    private void RefreshSelection(IControlRecords records, bool sourceChanged)
    {
        int total = records.SelectedCount;
        Span<long> after = stackalloc long[AtSpiWire.SelectionLimit];
        int count = total <= after.Length ? records.ReadSelectedKeys(after[..total]) : 0;
        var before = _selected.AsSpan(0, Math.Min(_selectedCount, AtSpiWire.SelectionLimit));
        if (!sourceChanged && total == _selectedCount && total <= after.Length && before.SequenceEqual(after[..count])) { return; }
        server.RememberSelectionDelivery(control, records);
        server.SelectionChanged(this);
        if (sourceChanged || total > AtSpiWire.SelectionLimit || _selectedCount > AtSpiWire.SelectionLimit) { return; }
        int changed = 0;
        foreach (long key in before) { if (!after[..count].Contains(key)) { changed++; } }
        foreach (long key in after[..count]) { if (!before.Contains(key)) { changed++; } }
        if (changed > AtSpiWire.SelectionLimit) { return; }
        foreach (long key in before)
        {
            if (!after[..count].Contains(key) && Record(key) is { } node) { server.SelectedRecordChanged(node, selected: false); }
        }
        foreach (long key in after[..count])
        {
            if (!before.Contains(key) && Record(key) is { } node) { server.SelectedRecordChanged(node, selected: true); }
        }
    }
}
