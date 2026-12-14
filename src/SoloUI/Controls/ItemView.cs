namespace SoloUI.Controls;

// Design: shared by ListView, TreeView and TableView; each control file carries its own look.
/// <summary>
/// The painted rows shared by <see cref="ListView"/>, <see cref="TreeView"/> and <see cref="TableView"/> (section 20): only
/// visible rows are read and painted, so ten million items never create ten million controls, and the selection is held
/// by the view, as position runs, separate from the painted rows.
/// </summary>
/// <remarks>
/// <para>
/// The selection survives scrolling, inserts and removals. With a source that has stable keys it also follows its items
/// through sorting, resets and changes made while the view was out of a window, whatever its size. Selection ranges are
/// tied to the order they selected, so selecting all of ten million items stores a range without copying their keys.
/// Without keys, a reset clears the selection, as positions no longer name the same items.
/// </para>
/// <para><see cref="SelectionChanged"/> occurs only when the selected positions changed.</para>
/// </remarks>
public abstract partial class ItemView : Control, IItemSourceListener
{
    private readonly RangeSet _selection = new();
    private readonly RangeSet _restored = new();
    private readonly List<ItemRange> _before = [];
    private int[] _found = [];
    private IItemOrderSnapshot? _order;
    private SelectionMode? _selectionMode;
    private int _focused = -1;
    private int _anchor = -1;
    private long _focusedKey;
    private bool _hasFocusedKey;
    private long _anchorKey;
    private bool _hasAnchorKey;
    private ItemSourceSubscription? _subscribed;
    private bool _sourceSelectionChanged;
    private bool _sourceSelectionMembershipChanged;
    private readonly ValueChangeEvent<EventArgs> _selectionChanged;
    private HandlerList<ItemEventArgs> _itemActivated;

    /// <summary>Creates a view: focusable, a Tab stop, with its scroll bars as parts.</summary>
    protected ItemView() : this(painted: true) { }

    private protected ItemView(bool painted)
    {
        _selectionChanged = new(this, (_, e) => OnSelectionChanged(e));
        Composition.Add(new SearchInput(this), CompositionLayer.Content);
        Focusable = true;
        if (painted) { InitializeRows(); }
    }

    /// <summary>Occurs after the selected positions changed, by the user, by code or by the data changing.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<EventArgs>? SelectionChanged
    {
        add
        {
            ThrowIfTerminal();
            _selectionChanged.Add(value);
        }

        remove => _selectionChanged.Remove(value);
    }

    /// <summary>Occurs when the user activates an item, by Enter or a double click.</summary>
    /// <exception cref="ObjectDisposedException">Subscribed after the view was disposed.</exception>
    public event UIHandler<ItemEventArgs>? ItemActivated
    {
        add
        {
            ThrowIfTerminal();
            _itemActivated.Add(value);
        }

        remove => _itemActivated.Remove(value);
    }

    /// <summary>Gets or sets how many items the user can select. <see cref="SelectionMode.One"/> by default.</summary>
    /// <remarks>Narrowing the mode keeps at most the focused item selected.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">Not a defined selection mode.</exception>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public SelectionMode SelectionMode
    {
        get => _selectionMode ?? SelectionMode.One;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Not a defined selection mode.");
            }

            SetSelectionMode(value);
        }
    }

    /// <summary>Clears the declared selection mode and restores the single-selection default.</summary>
    public void ResetSelectionMode() => SetSelectionMode(null);

    internal int SelectionModeRevision { get; private set; }

    private void SetSelectionMode(SelectionMode? value)
    {
        if (!Set(ref _selectionMode, value, Affects.Paint)) { return; }
        SelectionModeRevision++;
        if (SelectionMode != SelectionMode.Multiple && _selection.Count > 0)
        {
            ReplaceSelection(SelectionMode == SelectionMode.One && _focused >= 0 && _selection.Contains(_focused) ? _focused : -1);
        }
        Window?.ActiveDesignSurface?.SelectionModeChanged?.Invoke(this);
    }

    /// <summary>Gets or sets the focused item, which the keyboard moves, or -1 for none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not -1 and not the position of an item.</exception>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public int FocusedIndex
    {
        get => _focused;
        set => MoveCursor(value, anchor: false);
    }

    /// <summary>Gets how many items are selected.</summary>
    public int SelectedCount => _selection.Count;

    /// <summary>Gets the selected positions as sorted, separate runs.</summary>
    public IReadOnlyList<ItemRange> SelectedRanges => _selection.Ranges;

    /// <summary>Gets the number of items the view shows.</summary>
    public int ItemCount => Source?.Count ?? 0;

    /// <summary>Gets the source the rows come from.</summary>
    private protected abstract ItemSource? Source { get; }

    private protected int SelectionAnchor => _anchor;

    /// <summary>Gets whether the item at <paramref name="index"/> is selected.</summary>
    /// <param name="index">The item's position.</param>
    /// <returns>True when it is selected.</returns>
    public bool IsSelected(int index) => _selection.Contains(index);

    /// <summary>Selects only the item at <paramref name="index"/>, focusing it, or clears the selection with -1.</summary>
    /// <param name="index">The item's position, or -1.</param>
    /// <exception cref="ArgumentOutOfRangeException">Not -1 and not the position of an item.</exception>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public void Select(int index) => TrySelect(index);

    private bool TrySelect(int index)
    {
        if (!MoveCursor(index, anchor: true)) { return false; }
        ReplaceSelection(index);
        return true;
    }

    /// <summary>Adds the run of <paramref name="count"/> items at <paramref name="start"/> to the selection.</summary>
    /// <param name="start">The first item's position.</param>
    /// <param name="count">How many items.</param>
    /// <exception cref="InvalidOperationException">The view does not allow selecting several items.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The run is not inside the items.</exception>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public void SelectRange(int start, int count) => TrySelectRange(start, count);

    private bool TrySelectRange(int start, int count)
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        var expected = SelectionRevision;
        if (SelectionMode != SelectionMode.Multiple)
        {
            throw new InvalidOperationException("Selecting several items needs SelectionMode.Multiple.");
        }

        int total = ItemCount;
        if (IsDisposingOrDisposed || expected != SelectionRevision) { return false; }
        if (start < 0 || count < 0 || start > total - count)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "The run is not inside the items.");
        }

        RevalidateDetachedOrder();
        if (IsDisposingOrDisposed || expected != SelectionRevision) { return false; }
        // A run already selected changes nothing.
        var before = _selection.Count;
        AddRun(start, count);
        if (_selection.Count != before)
        {
            SelectionUpdated();
        }
        return true;
    }

    /// <summary>Selects every item, as one run, in a view that allows selecting several.</summary>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public void SelectAll()
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        if (SelectionMode != SelectionMode.Multiple || ItemCount == 0) { return; }
        var order = Source?.GetOrderSnapshot();
        if (_selection.Count != ItemCount || _order != order)
        {
            _order = order;
            SelectOnly(0, ItemCount);
            SelectionUpdated();
        }
    }

    /// <summary>Clears the selection.</summary>
    /// <exception cref="ObjectDisposedException">The view is disposed.</exception>
    public void ClearSelection()
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        ReplaceSelection(-1);
    }

    /// <summary>Runs when the selected positions changed, before the <see cref="SelectionChanged"/> handlers.</summary>
    /// <param name="e">Empty arguments.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnSelectionChanged(EventArgs e) => default;

    /// <summary>Runs when the user activates an item, before the <see cref="ItemActivated"/> handlers.</summary>
    /// <param name="e">The item.</param>
    /// <returns>A task the framework observes.</returns>
    protected virtual ValueTask OnItemActivated(ItemEventArgs e) => default;

    /// <inheritdoc/>
    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        Subscribe();

        // Edge case: the data may have changed while detached, unheard; the selection is found again by its keys, or kept
        // within the items, and every row is read again.
        var snapshot = Snapshot();
        int selected = _selection.Count;
        Revalidate(reset: false);
        RefreshSourceState();
        RaiseIfChanged(snapshot, selected != _selection.Count);
        ForgetRows();
        PublishSourceChanges();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        _subscribed?.Remove();
        _subscribed = null;
        _sourceSelectionChanged = false;
        _sourceSelectionMembershipChanged = false;
        CancelSearch();
        base.OnDetached(window);
    }

    /// <summary>Raises <see cref="ItemActivated"/> for the item at <paramref name="index"/>: the hook, then the handlers.</summary>
    private protected ValueTask ActivateItemAsync(int index)
    {
        var e = new ItemEventArgs(index);
        var hook = OnItemActivated(e);
        if (!hook.IsCompletedSuccessfully)
        {
            return ActivateAfterAsync(hook, e);
        }

        _ = hook.AsTask();
        return _itemActivated.RaiseAsync(this, e);
    }

    /// <summary>Clears the selection, focus and scrolling for a new source, subscribing to it while attached.</summary>
    private protected void SourceReplaced()
    {
        SourceRevision++;
        if (Window is not null)
        {
            Subscribe();
        }

        var had = _selection.Count > 0;
        _sourceSelectionChanged = false;
        _sourceSelectionMembershipChanged = false;
        ClearRuns();
        _order = Source?.GetOrderSnapshot();
        _focused = -1;
        _anchor = -1;
        _hasFocusedKey = false;
        _hasAnchorKey = false;
        CancelSearch();
        ResetScroll();
        ForgetRows();
        Invalidate(Affects.Measure | Affects.Paint);
        if (had)
        {
            SelectionUpdated();
        }
    }

    /// <summary>Finds the selection again by its keys after the source reordered, as a sort does without a reset.</summary>
    private protected void SelectionReordered()
    {
        var snapshot = Snapshot();
        int selected = _selection.Count;
        Revalidate(reset: true);
        RaiseIfChanged(snapshot, selected != _selection.Count);
        ForgetRows();
    }

    void IItemSourceListener.SourceReordered()
    {
        RevalidateSourceSelection();
        ForgetRows();
        ItemsReordered();
    }

    /// <summary>Called after items were inserted, once the selection followed them, as a table's editor follows its row.</summary>
    private protected virtual void ItemsInserted(int index, int count)
    {
    }

    /// <summary>Called after items were removed, once the selection followed them.</summary>
    private protected virtual void ItemsRemoved(int index, int count)
    {
    }

    /// <summary>Called after a reset, once the selection was found again.</summary>
    private protected virtual void ItemsReset()
    {
    }

    private protected virtual void ItemsReordered()
    {
    }

    private protected virtual void ItemsChanged(int index, int count)
    {
        if (!HasRowLayers() || !UsesBasePaint) { Invalidate(Affects.Paint); return; }
        Invalidate(Affects.None);
        var area = RowArea;
        if (area.Width <= 0 || area.Height <= 0) { return; }
        int end = Math.Min(ItemCount, index + count);
        for (int at = Math.Max(FirstVisibleRow, index); at < end; at++)
        {
            var row = RowBounds(at, area);
            if (row.Top >= area.Bottom) { break; }
            InvalidateRegion(System.Drawing.RectangleF.Intersect(row, area));
        }
    }

    /// <summary>Drops the event handlers and the source subscription, as the view's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        _subscribed?.Remove();
        _subscribed = null;
        _order = null;
        ForgetCachedRows();
        Array.Clear(_cachedText);
        Array.Clear(_cachedCells);
        Array.Clear(_spareText);
        Array.Clear(_spareCells);
        CancelSearch();
        _itemActivated = default;
        return base.ReleaseFrameworkState();
    }

    void IItemSourceListener.SourceReset()
    {
        RevalidateSourceSelection();
        ForgetRows();
        Invalidate(Affects.Measure | Affects.Paint);
        ItemsReset();
    }

    void IItemSourceListener.SourceInserted(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        var moved = SelectionReaches(index);
        int selected = _selection.Count;
        _selection.Insert(index, count);
        _sourceSelectionMembershipChanged |= selected != _selection.Count;

        _order = Source?.GetOrderSnapshot();
        _focused = _focused >= index ? _focused + count : _focused;
        _anchor = _anchor >= index ? _anchor + count : _anchor;
        RefreshCursorKeys();
        ShiftRows(index, count);
        Invalidate(Affects.Measure | Affects.Paint);
        _sourceSelectionChanged |= moved;

        ItemsInserted(index, count);
    }

    void IItemSourceListener.SourceRemoved(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        var moved = SelectionReaches(index);
        int selected = _selection.Count;
        _selection.RemoveItems(index, count);
        _sourceSelectionMembershipChanged |= selected != _selection.Count;

        _order = Source?.GetOrderSnapshot();
        _focused = Shifted(_focused, index, count);
        _anchor = Shifted(_anchor, index, count);
        RefreshCursorKeys();
        ShiftRows(index, -count);
        Invalidate(Affects.Measure | Affects.Paint);
        _sourceSelectionChanged |= moved;

        ItemsRemoved(index, count);
    }

    void IItemSourceListener.SourceChanged(int index, int count)
    {
        ForgetRows(index, count);
        ItemsChanged(index, count);
    }

    void IItemSourceListener.PublishNotifications(ItemSourceSubscription subscription)
    {
        if (_subscribed != subscription) { return; }
        var failures = default(CleanupFailures);
        failures.Capture(this, static view => view.PublishSourceChanges());
        if (_subscribed == subscription && _sourceSelectionChanged)
        {
            _sourceSelectionChanged = false;
            bool membership = _sourceSelectionMembershipChanged;
            _sourceSelectionMembershipChanged = false;
            failures.Capture((View: this, Membership: membership), static state => state.View.SelectionUpdated(state.Membership));
        }
        failures.ThrowIfAny();
    }

    private protected virtual void RefreshSourceState() { }

    private protected virtual void PublishSourceChanges() { }

    /// <summary>Chooses an item as a press or key does: plain replaces the selection, Ctrl toggles, Shift extends.</summary>
    private protected void ApplyChoice(int index, bool toggle, bool extend)
    {
        var multiple = SelectionMode == SelectionMode.Multiple;
        if (multiple && extend && _anchor >= 0)
        {
            var expected = CursorState;
            int count = ItemCount;
            if (IsDisposingOrDisposed || CursorState != expected || expected.Anchor >= count ||
                !MoveCursor(index, anchor: false) || SelectionRevision != expected.Revision || _anchor != expected.Anchor) { return; }
            var snapshot = Snapshot();
            SelectOnly(Math.Min(expected.Anchor, index), Math.Abs(index - expected.Anchor) + 1);
            RaiseIfChanged(snapshot);
            return;
        }

        if (multiple && toggle)
        {
            if (!MoveCursor(index, anchor: true)) { return; }
            if (_selection.Contains(index))
            {
                RemoveRun(index, 1);
            }
            else
            {
                AddRun(index, 1);
            }

            SelectionUpdated();
            return;
        }

        Select(index);
    }

    // A position after removed items moves back; one inside them goes to the item now in their place, or the last item.
    private int Shifted(int position, int index, int count)
    {
        if (position < index)
        {
            return position;
        }

        return position >= index + count ? position - count : Math.Min(index, ItemCount - 1);
    }

    // Whether a change at index moves or removes selected positions: some run ends after it.
    private bool SelectionReaches(int index) => _selection.Ranges is { Count: > 0 } runs && runs[^1].End > index;

    private void Subscribe()
    {
        if (_subscribed?.Source == Source)
        {
            return;
        }

        _subscribed?.Remove();
        _subscribed = Source?.AddListener(this);
    }

    // Clearing an already empty selection can still change the anchor without advancing membership.
    private (RecordSelectionRevision Revision, int Anchor, int Focus) CursorState => (SelectionRevision, _anchor, _focused);

    private bool MoveCursor(int index, bool anchor, bool reveal = false)
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        var expected = CursorState;
        int count = ItemCount;
        if (IsDisposingOrDisposed || CursorState != expected) { return false; }
        if (index < -1 || index >= count)
        {
            throw new ArgumentOutOfRangeException(anchor ? nameof(index) : "value", index, "Not the position of an item.");
        }

        RevalidateDetachedOrder();
        if (IsDisposingOrDisposed || SelectionRevision != expected.Revision) { return false; }
        // Detached order reconciliation can move the old cursors to their current positions.
        expected = CursorState;
        // An order lookup can replace the source. Resolve once before writing either cursor.
        bool hasKey = TryGetKey(index, out long key);
        if (IsDisposingOrDisposed || CursorState != expected) { return false; }
        if (anchor)
        {
            _anchor = index;
            _anchorKey = key;
            _hasAnchorKey = hasKey;
            if (index < 0) { return true; }
        }
        _focusedKey = key;
        _hasFocusedKey = hasKey;
        bool changed = _focused != index;
        _focused = index;
        if (index >= 0 && (changed || reveal)) { RevealItem(index); }
        if (IsDisposingOrDisposed || CursorState != (expected.Revision, anchor ? index : expected.Anchor, index)) { return false; }
        if (changed) { Invalidate(Affects.Paint); }
        return true;
    }

    // The selection becomes the one item at index, or nothing; None mode selects nothing.
    private void ReplaceSelection(int index)
    {
        var target = index >= 0 && SelectionMode != SelectionMode.None ? index : -1;
        var unchanged = target < 0 ? _selection.Count == 0 : _selection.Count == 1 && _selection.Contains(target);
        if (unchanged)
        {
            return;
        }

        ClearRuns();
        if (target >= 0)
        {
            AddRun(target, 1);
        }

        SelectionUpdated();
    }

    private void SelectionUpdated(bool membershipChanged = true)
    {
        if (membershipChanged) { DescriptionSelectionVersion++; }
        Invalidate(Affects.Paint);
        _selectionChanged.Raise(EventArgs.Empty);
    }

    private async ValueTask ActivateAfterAsync(ValueTask hook, ItemEventArgs e)
    {
        await hook;
        await _itemActivated.RaiseAsync(this, e);
    }

    // A copy of the selected runs, to tell whether a change really changed the selected positions.
    private List<ItemRange> Snapshot()
    {
        _before.Clear();
        _before.AddRange(_selection.Ranges);
        return _before;
    }

    private void RaiseIfChanged(List<ItemRange> snapshot, bool membershipChanged = true)
    {
        if (SelectionDiffers(snapshot)) { SelectionUpdated(membershipChanged); }
    }

    private void RevalidateSourceSelection()
    {
        var snapshot = Snapshot();
        int selected = _selection.Count;
        Revalidate(reset: true);
        _sourceSelectionChanged |= SelectionDiffers(snapshot);
        // Restoring existing keys can only discard selected membership, never add it. Equal count proves the same
        // selected keys at any size; moved positions still raise the ordinary event and independent order revision.
        _sourceSelectionMembershipChanged |= selected != _selection.Count;
    }

    private bool SelectionDiffers(List<ItemRange> snapshot)
    {
        var now = _selection.Ranges;
        var same = now.Count == snapshot.Count;
        for (var at = 0; same && at < now.Count; at++)
        {
            same = now[at] == snapshot[at];
        }

        return !same;
    }
}
