using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class ItemView : IControlRecords, IControlRecordSelection
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.List;
        description.Name = ToolTipText ?? "";
        description.Records = this;
        if (SelectionMode == SelectionMode.Multiple) { description.State |= ControlDescriptionState.MultipleSelection; }
    }

    private int DescriptionSelectionVersion { get; set; }

    RecordSelectionRevision IControlRecordSelection.Revision => SelectionRevision;

    private RecordSelectionRevision SelectionRevision => new(Attachment, SourceRevision,
        Source?.OrderVersion ?? 0, DescriptionSelectionVersion, SelectionModeRevision);

    bool IControlRecordSelection.ReplaceSelection(ReadOnlySpan<long> keys, RecordSelectionRevision expected, Func<bool> available)
    {
        if (IsDisposingOrDisposed || !CanTakeInput || SelectionMode != SelectionMode.Multiple ||
            SelectionRevision != expected || DescriptionSource is not { } source) { return false; }

        var indices = new int[keys.Length];
        if (!ResolveSelection(source, keys, indices, expected)) { return false; }
        Array.Sort(indices);
        var next = new RangeSet();
        for (int i = 0; i < indices.Length;)
        {
            int start = indices[i++];
            int end = start + 1;
            while (i < indices.Length && indices[i] <= end) { end = indices[i++] + 1; }
            next.Add(start, end - start);
        }

        // Source lookups and the last availability check can call application code.
        if (!available() || IsDisposingOrDisposed || !CanTakeInput || !ReferenceEquals(source, Source) ||
            SelectionMode != SelectionMode.Multiple || SelectionRevision != expected) { return false; }
        if (_selection.Ranges.SequenceEqual(next.Ranges)) { return true; }
        _selection.ReplaceWith(next);
        SelectionUpdated();
        return true;
    }

    private bool ResolveSelection(ItemSource source, ReadOnlySpan<long> keys, Span<int> indices, RecordSelectionRevision expected)
    {
        bool keyed = source.HasKeys;
        var order = keyed ? source.GetOrderSnapshot() : null;
        int count = order?.Count ?? source.Count;
        for (int i = 0; i < keys.Length; i++)
        {
            long key = keys[i];
            if (!keyed && (key < 0 || key >= count)) { return false; }
            int index = keyed ? order?.IndexOfKey(key) ?? source.IndexOfKey(key) : (int)key;
            if ((uint)index >= (uint)count || SelectionRevision != expected ||
                (keyed && (order?.GetKey(index) ?? source.GetKey(index)) != key)) { return false; }
            indices[i] = index;
        }
        return true;
    }

    private ItemSource? DescriptionSource
    {
        get { VerifyPartOwnerAccess(); ThrowIfTerminal(); return Source; }
    }

    object IControlRecords.SourceIdentity => DescriptionSource ?? (object)this;
    int IControlRecords.Version => DescriptionSource is { HasKeys: false } source ? source.OrderVersion : 0;
    int IControlRecords.OrderVersion => DescriptionSource?.OrderVersion ?? 0;
    int IControlRecords.SelectionVersion
    {
        get { _ = DescriptionSource; return DescriptionSelectionVersion; }
    }
    int IControlRecords.Count => DescriptionSource?.Count ?? 0;
    int IControlRecords.SelectedCount
    {
        get { _ = DescriptionSource; return SelectedCount; }
    }

    long? IControlRecords.FocusedKey => DescriptionSource is { } source && HasKeyboardFocus &&
        FocusedIndex >= 0 ? DescriptionRecordKey(source, FocusedIndex) : null;

    long? IControlRecords.HitTest(PointF point)
    {
        var source = DescriptionSource;
        var origin = WindowOrigin;
        int index = RowAt(new(point.X - origin.X, point.Y - origin.Y));
        return source is not null && index >= 0 ? DescriptionRecordKey(source, index) : null;
    }

    long IControlRecords.GetKey(int index)
    {
        if (DescriptionSource is not { } source || index < 0) { throw new ArgumentOutOfRangeException(nameof(index)); }
        return DescriptionRecordKey(source, index) ?? throw new ArgumentOutOfRangeException(nameof(index));
    }

    private protected long? DescriptionRecordKey(ItemSource source, int index)
    {
        var expected = DescriptionOrder;
        bool keyed = source.HasKeys;
        var order = keyed ? source.GetOrderSnapshot() : null;
        int count = order?.Count ?? source.Count;
        if ((uint)index >= (uint)count || IsDisposingOrDisposed || DescriptionOrder != expected) { return null; }
        long key = keyed ? order?.GetKey(index) ?? source.GetKey(index) : index;
        return !IsDisposingOrDisposed && DescriptionOrder == expected ? key : null;
    }

    int IControlRecords.IndexOfKey(long key) => DescriptionRecordIndex(DescriptionSource, key);

    private (int Attachment, int Binding, int Order) DescriptionOrder => (Attachment, SourceRevision, Source?.OrderVersion ?? 0);

    private int DescriptionRecordIndex(ItemSource? source, long key)
    {
        if (source is null) { return -1; }
        var expected = DescriptionOrder;
        int index = source.HasKeys ? source.GetOrderSnapshot()?.IndexOfKey(key) ?? source.IndexOfKey(key)
            : key >= 0 && key < source.Count ? (int)key : -1;
        return !IsDisposingOrDisposed && DescriptionOrder == expected ? index : -1;
    }

    int IControlRecords.ReadSelectedKeys(Span<long> keys)
    {
        var source = DescriptionSource;
        if (source is null || keys.IsEmpty) { return 0; }
        var expected = SelectionRevision;
        // Provider callbacks can replace the live ranges. Finish enumerating positions before resolving any key.
        int written = 0;
        foreach (var range in SelectedRanges)
        {
            for (int index = range.Start; index < range.End && written < keys.Length; index++)
            { keys[written++] = index; }
            if (written == keys.Length) { break; }
        }
        for (int i = 0; i < written; i++)
        {
            if (DescriptionRecordKey(source, (int)keys[i]) is not { } key || SelectionRevision != expected)
            {
                keys[..written].Clear();
                return 0;
            }
            keys[i] = key;
        }
        return written;
    }

    ControlDescription IControlRecords.Describe(long key) => DescribeRecord(key, null, null);

    internal ControlDescription DescribeRecord(long key, ControlDescription? owner, string? name)
    {
        var source = DescriptionSource;
        int index = DescriptionRecordIndex(source, key);
        if (source is null || index < 0) { throw new KeyNotFoundException("The described record is no longer in this source."); }
        var expected = DescriptionOrder;
        var description = owner ?? Describe();
        if (IsDisposingOrDisposed || DescriptionOrder != expected)
        { throw new KeyNotFoundException("The order changed while describing the record."); }
        description.Role = description.Role switch
        {
            ControlRole.Table => ControlRole.Row,
            ControlRole.Tree => ControlRole.TreeItem,
            _ => ControlRole.ListItem,
        };
        description.Name = name ?? source.GetText(index);
        if (IsDisposingOrDisposed || DescriptionOrder != expected)
        { throw new KeyNotFoundException("The order changed while reading the record."); }
        description.Records = null;
        var row = InspectorRowBounds(index);
        var origin = WindowOrigin;
        description.Bounds = new RectangleF(origin.X + row.X, origin.Y + row.Y, row.Width, row.Height);
        description.State &= ~(ControlDescriptionState.Focused | ControlDescriptionState.Selected | ControlDescriptionState.Offscreen);
        if (HasKeyboardFocus && FocusedIndex == index) { description.State |= ControlDescriptionState.Focused; }
        if (IsSelected(index)) { description.State |= ControlDescriptionState.Selected; }
        if (!IsVisibleInTree || !InspectorRowVisible(index)) { description.State |= ControlDescriptionState.Offscreen; }
        description.Actions = DescriptionRecordActions;
        return description;
    }

    private ControlAction DescriptionRecordActions => ControlAction.Focus | ControlAction.Invoke | ControlAction.ScrollIntoView |
        (SelectionMode == SelectionMode.None ? ControlAction.None : ControlAction.Select | ControlAction.RemoveSelection) |
        (SelectionMode == SelectionMode.Multiple ? ControlAction.AddSelection : ControlAction.None);

    ValueTask<bool> IControlRecords.PerformActionAsync(long key, ControlAction action, string? value)
    {
        int index = DescriptionRecordIndex(DescriptionSource, key);
        if (index < 0) { throw new KeyNotFoundException("The described record is no longer in this source."); }
        if (!CanPerformDescriptionAction(action, DescriptionRecordActions)) { return new(false); }
        return PerformDescriptionRecordActionCoreAsync(index, action, value);
    }

    /// <summary>Performs a supported action on an indexed record through the view's existing input operations.</summary>
    protected virtual ValueTask<bool> PerformDescriptionRecordActionCoreAsync(int index, ControlAction action, string? value)
    {
        switch (action)
        {
            case ControlAction.Focus:
                return new(MoveCursor(index, anchor: false, reveal: true) && Focus());
            case ControlAction.Select:
                return new(TrySelect(index));
            case ControlAction.AddSelection:
                return new(TrySelectRange(index, 1));
            case ControlAction.RemoveSelection:
                if (IsSelected(index)) { RemoveRun(index, 1); SelectionUpdated(); }
                return new(true);
            case ControlAction.ScrollIntoView:
                ScrollIntoView(index);
                return new(true);
            case ControlAction.Invoke:
                return InvokeDescriptionRecordAsync(index);
            default: return new(false);
        }
    }

    private async ValueTask<bool> InvokeDescriptionRecordAsync(int index)
    {
        await ActivateItemAsync(index);
        return true;
    }
}

public partial class TableView
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Table;
    }
}

public partial class TreeView
{
    /// <inheritdoc/>
    protected override void DescribeCore(ref ControlDescription description)
    {
        base.DescribeCore(ref description);
        description.Role = ControlRole.Tree;
    }
}
