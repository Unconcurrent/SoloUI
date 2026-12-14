// Design: ComboBox.
// Look: Field ControlHeight high: 1 px Input border, Background fill, chosen text 13 Foreground at FieldPadding from
//   the start, a SmallIconSize chevron-down MutedForeground at FieldPadding from the end. Focused or open: the border
//   turns Ring. Dropdown: Popup look with PopupPadding, as wide as the field at least, items MenuItemHeight high with
//   FieldPadding, at most 12 items before it scrolls. The hovered item fills the hover mix of Popover; the chosen item
//   fills Primary with PrimaryForeground. Error: Destructive border and the message in SmallFont below with
//   SpacingUnit between. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.
// Behaviour: Click, Alt+Down or F4 opens; Up and Down change the choice while closed and move the highlight while
//   open; typing jumps to the next item starting with the typed prefix; Enter commits; Escape closes without changing
//   the choice. Editable mode puts a TextBox in the field and filters the list as you type.

using System.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A choice field with an optional editable draft and a native suggestion popup.</summary>
public partial class ComboBox : TextField, ICellEditor<string>
{
    private readonly FieldIcon _arrow;
    private readonly ValueChangeEvent<EventArgs> _selectionChanged;
    private IReadOnlyList<string> _items = Array.Empty<string>();
    private int? _selectedIndex;
    private bool _keyedItems;
    private bool _preparingBoundItems;
    private bool? _editable;
    private long? _cancelledRevision;
    private bool _editorAbandoned;
    private Popup? _popup;
    private ChoiceList? _choices;

    /// <summary>Creates a choice field with no selection.</summary>
    public ComboBox() : base(new TextDocument(), multiline: false)
    {
        Editing.ReadOnlyCommitText = (text, _) => TypeAhead(text, list: null);
        Editing.CompleteInsertion = CompleteEditableInsertion;
        Editing.CompositionCancelled = WithdrawStaleCompletion;
        RefreshReadOnly();
        _arrow = new FieldIcon("chevron-down", ToggleChoices, () => !Editable);
        AddPart(_arrow, above: true);
        _selectionChanged = new(this);
    }

    /// <summary>Gets the editable declarations for the choice field.</summary>
    public static new DesignTable<ComboBox> DesignInfo { get; } =
        DesignTable.Extend<ComboBox>(TextField.DesignInfo, static () => new ComboBox())
            .Value(nameof(Items), static field => field.Items, static (field, value) => field.Items = value,
                static (ComboBox field, out IReadOnlyList<string> value) => (value = field._items).Count != 0,
                static field => field.Items = Array.Empty<string>(), WriteItems)
            .Value(nameof(SelectedIndex), static field => field.SelectedIndex, static (field, value) => field.SelectedIndex = value,
                static (ComboBox field, out int value) => (value = field.SelectedIndex) >= 0,
                static field => field.AssignSelection(null), CodeWriters.WholeNumber)
            .Value(nameof(Editable), static field => field.Editable, static (field, value) => field.Editable = value,
                static (ComboBox field, out bool value) => field.ReadEditable(out value),
                static field => field.AssignEditable(null), CodeWriters.Boolean)
            .Event<EventArgs>(nameof(SelectionChanged), static (field, handler) => field.SelectionChanged += handler,
                static (field, handler) => field.SelectionChanged -= handler, isDefault: true)
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets the choice labels or replaces them with a plain string snapshot.</summary>
    /// <remarks>Setting this property ends any typed binding on this field.</remarks>
    public IReadOnlyList<string> Items
    {
        get => _items;
        set => AssignItems(value);
    }

    internal IReadOnlyList<string> AssignItems(IReadOnlyList<string> value)
    {
        VerifyMutable();
        VerifyItemsNotPreparing();
        ArgumentNullException.ThrowIfNull(value);
        var items = value.ToArray();
        foreach (string item in items)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(value));
        }

        var published = Array.AsReadOnly(items);
        PublishItems(published, SelectedItem is { } previous ? FindItem(published, previous) : null, keyed: false);
        return published;
    }

    /// <summary>Binds records using their display text and unique stable keys.</summary>
    /// <typeparam name="TItem">The type of record.</typeparam>
    /// <param name="items">A stable indexed order, or a sequence to materialize. Do not mutate a published order.</param>
    /// <param name="text">Selects each record's non-null display text.</param>
    /// <param name="key">Selects each record's unique stable key.</param>
    /// <returns>The typed binding for reading and replacing choices.</returns>
    /// <remarks>An initial binding starts with no committed choice. An editable draft is preserved.</remarks>
    public ComboBoxItems<TItem> BindItems<TItem>(IEnumerable<TItem> items, Func<TItem, string> text,
        Func<TItem, long> key) where TItem : notnull
    {
        var binding = new ComboBoxItems<TItem>(this, text, key);
        PublishBoundItems(binding, items, replace: false);
        return binding;
    }

    internal void PublishBoundItems<TItem>(ComboBoxItems<TItem> binding, IEnumerable<TItem> items, bool replace)
        where TItem : notnull
    {
        VerifyMutable();
        VerifyItemsNotPreparing();
        var previous = binding.Published;
        if (replace && previous is null) { throw new InvalidOperationException("This choice binding is no longer in use."); }

        ComboBoxItems<TItem>.Labels next;
        _preparingBoundItems = true;
        try { next = binding.Prepare(items); }
        finally { _preparingBoundItems = false; }
        VerifyMutable();

        int? selection = null;
        if (previous is not null && _selectedIndex is int index)
        {
            int retained = next.Source.IndexOfKey(previous.Source.GetKey(index));
            if (retained >= 0) { selection = retained; }
        }
        PublishItems(next, selection, keyed: true);
    }

    private void VerifyItemsNotPreparing()
    {
        if (_preparingBoundItems)
        {
            throw new InvalidOperationException("A collection or selector cannot also change its choice binding or selection.");
        }
    }

    private void PublishItems(IReadOnlyList<string> published, int? selection, bool keyed)
    {
        var previous = SelectedItem;
        string? prefix = !Editing.HasPreedit && ReadActiveCompletion() is { } completion ? Text[..completion.PrefixLength] : null;
        bool preserveDraft = prefix is not null || Editable && (Editing.HasPreedit || Text != (previous ?? string.Empty));
        _items = published;
        _keyedItems = keyed;
        if (!Editing.HasPreedit) { _completion = null; }
        AssignSelection(selection, updateText: !preserveDraft, explicitChoice: false, restoredText: prefix);
        _prefix = string.Empty;
        RefreshChoices();
        Window?.ActiveDesignSurface?.ComboItemsChanged?.Invoke(this);
    }

    /// <summary>Gets or sets the committed choice index. Minus one clears selection.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex ?? -1;
        set
        {
            VerifyMutable();
            ArgumentOutOfRangeException.ThrowIfLessThan(value, -1);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, _items.Count);
            AssignSelection(value < 0 ? null : value);
        }
    }

    /// <summary>Gets the last committed choice, or null before a choice has been committed.</summary>
    public string? SelectedItem => _selectedIndex is int index ? _items[index] : null;

    /// <summary>Gets or sets whether users can type and filter choices in the field.</summary>
    public bool Editable { get => _editable ?? false; set => AssignEditable(value); }

    /// <summary>Occurs when the committed choice changes.</summary>
    public event UIHandler<EventArgs>? SelectionChanged
    {
        add => _selectionChanged.Add(value);
        remove => _selectionChanged.Remove(value);
    }

    string ICellEditor<string>.Value
    {
        get => SelectedItem ?? string.Empty;
        set
        {
            VerifyMutable();
            ArgumentNullException.ThrowIfNull(value);
            _editorAbandoned = false;
            AssignSelection(FindItem(value));
            Text = value;
        }
    }

    /// <summary>Validates the draft against the available choices and commits its value.</summary>
    public ValueTask<Result<string, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        VerifyMutable();
        if (_editorAbandoned || DraftCancelled || cancellationToken.IsCancellationRequested)
        {
            return new(new Result<string, Exception>(new OperationCanceledException(cancellationToken)));
        }

        if ((Editable ? ReadActiveCompletion()?.Index ?? FindDraftItem() : _selectedIndex) is not int index)
        {
            return new(new Result<string, Exception>(new FormatException("Choose an item from the list.")));
        }

        var accepted = _items[index];
        AssignSelection(index);
        return new(new Result<string, Exception>(accepted));
    }

    /// <summary>Restores the committed choice and closes its suggestions.</summary>
    /// <remarks>
    /// An actual change to editable text starts a new ordinary draft. Until then, committing the cancelled draft reports cancellation.
    /// An abandoned cell-editor draft requires a new value through its editor interface.
    /// </remarks>
    public void Cancel() => CancelDraft(abandonEditor: false);

    void ICellEditor<string>.Cancel() => CancelDraft(abandonEditor: true);

    private bool DraftCancelled => _cancelledRevision is { } revision && (!Editable || revision == Document.Revision);

    private void CancelDraft(bool abandonEditor)
    {
        VerifyMutable();
        _editorAbandoned |= abandonEditor;
        _completion = null;
        RestoreCancelledText(SelectedItem ?? string.Empty);
        _popup?.Close();
    }

    private void RestoreCancelledText(string value)
    {
        long restoredRevision = Document.Revision;
        using (var current = Document.Read())
        {
            if (!current.Span.SequenceEqual(value)) { restoredRevision = checked(restoredRevision + 1); }
        }

        // Record the rollback revision before publishing it. A reentrant edit belongs to a newer draft.
        _cancelledRevision = restoredRevision;
        Text = value;
    }

    private float ChoiceTargetWidth => Math.Max(EffectiveTheme.Metrics.ControlHeight,
        EffectiveTheme.Metrics.SmallIconSize + (2 * EffectiveTheme.Metrics.FieldPadding));

    internal override float TrailingInset => Math.Max(0, ChoiceTargetWidth + EffectiveTheme.Metrics.BorderWidth +
        EffectiveTheme.Metrics.IconGap - Padding.Right);

    private protected override bool IsFieldCommand => !Editable;

    /// <inheritdoc/>
    protected override void ArrangeCore(SizeF size)
    {
        base.ArrangeCore(size);
        _arrow.ArrangeExact(ReadArrowSlot(FieldBounds));
    }

    internal override bool HasStockResizeAdornments => GetType() == typeof(ComboBox) &&
        CompositionIfAny?.Parts.Count == 9 && Children is [var part] && part == _arrow && _arrow.HasStockResizePaint;

    internal override (FieldAdornment First, FieldAdornment Second) ReadResizeAdornments(SizeF size, RectangleF field) =>
        (new(_arrow, ReadArrowSlot(field)), default);

    private RectangleF ReadArrowSlot(RectangleF field)
    {
        // The canvas rounds the stroke once, then insets both physical edges by that many pixels.
        float scale = Surface?.Scale ?? 1;
        float border = EffectiveTheme.Metrics.BorderWidth;
        int stroke = border > 0 ? Math.Max(1, LayoutRounding.PhysicalEdge(border, scale)) : 0;
        float edge = LayoutRounding.LogicalEdge(stroke, scale);
        float right = LayoutRounding.LogicalEdge(LayoutRounding.PhysicalEdge(field.Right, scale), scale);
        float height = LayoutRounding.LogicalEdge(LayoutRounding.PhysicalEdge(field.Height, scale), scale);
        float width = Math.Min(ChoiceTargetWidth, Math.Max(0, right - field.Left - 2 * edge));
        return new(Math.Max(0, right - edge - width), Math.Min(edge, height), width, Math.Max(0, height - 2 * edge));
    }

    /// <inheritdoc/>
    protected override ValueTask OnTextChanged(EventArgs e)
    {
        if (_popup is { IsOpen: true } && Editable)
        {
            RefreshChoices();
        }

        return base.OnTextChanged(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F4 && e.Modifiers == KeyModifiers.None || e.Key == Key.Down && e.Modifiers == KeyModifiers.Alt)
        {
            e.Handled = true;
            return ToggleChoices(e.Invocation);
        }

        if (e.Modifiers == KeyModifiers.None && HandleChoiceKey(e.Key))
        {
            e.Handled = true;
        }

        return base.OnKeyDown(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (IsFieldCommand && e.Button == PointerButton.Left && ContainsFieldPoint(e.WindowPosition))
        {
            e.Handled = true;
            return ToggleChoices(e.Invocation);
        }

        return base.OnPointerDown(e);
    }

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => IsFieldCommand ? TouchGestures.Tap : base.SupportedTouchGestures;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (!IsFieldCommand)
        {
            base.OnTouchGesture(in gesture);
            return;
        }
        if (gesture is not { Kind: TouchGestures.Tap, Phase: TouchGesturePhase.Completed } ||
            !ContainsFieldPoint(gesture.Start) || !ContainsFieldPoint(gesture.Position) || Surface?.Host is not { } host)
        {
            return;
        }
        var invocation = host.Root.Router.CaptureInvocation(this, InvocationKind.Touch);
        host.Application.Boundary.Observe(ToggleChoices(invocation));
    }

    internal override void FocusLeft()
    {
        if (Editable)
        {
            _popup?.Close();
        }

        base.FocusLeft();
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        CleanupFailures failures = default;
        if (_popup is { } popup)
        {
            failures.Add(window.Popups.RemoveCapturing(popup, out _));
            _popup = null;
            _choices = null;
            failures.Capture(popup, static showing => showing.Dispose());
        }

        failures.Capture((Field: this, Window: window), static state => state.Field.DetachBase(state.Window));
        failures.ThrowIfAny();
    }

    private void DetachBase(Window window) => base.OnDetached(window);

    private void AssignEditable(bool? value)
    {
        VerifyMutable();
        bool cancelled = DraftCancelled;
        if (Set(ref _editable, value, Affects.Paint))
        {
            _completion = null;
            // Changes made while noneditable must not open a draft when editing is enabled.
            _cancelledRevision = cancelled ? Document.Revision : null;
            RefreshReadOnly();
            _popup?.Close();
            if (!Editable)
            {
                UpdateChoiceText();
            }
            Window?.ActiveDesignSurface?.ComboChoiceChanged?.Invoke(this);
        }
    }

    private int? FindItem(string value) => FindItem(_items, value);

    private int? FindDraftItem()
    {
        string text = Text;
        return _keyedItems && string.Equals(SelectedItem, text, StringComparison.Ordinal) ? _selectedIndex : FindItem(text);
    }

    internal static int? FindItem(IReadOnlyList<string> items, string value)
    {
        int? insensitive = null;
        for (int index = 0; index < items.Count; index++)
        {
            if (string.Equals(items[index], value, StringComparison.Ordinal)) { return index; }
            if (insensitive is null && string.Equals(items[index], value, StringComparison.OrdinalIgnoreCase))
            {
                insensitive = index;
            }
        }

        return insensitive;
    }

    // History can restore a captured editable draft together with its committed choice.
    internal void RestoreDesignSelection(int index, string text)
    {
        VerifyMutable();
        ArgumentOutOfRangeException.ThrowIfLessThan(index, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _items.Count);
        AssignSelection(index < 0 ? null : index, restoredText: text);
    }

    private void AssignSelection(int? index, bool updateText = true, bool explicitChoice = true, string? restoredText = null)
    {
        VerifyItemsNotPreparing();
        if (explicitChoice)
        {
            _cancelledRevision = null;
            _completion = null;
        }
        var changed = _selectedIndex != index;
        _selectedIndex = index;
        if (restoredText is not null) { Text = restoredText; }
        else if (updateText) { UpdateChoiceText(); }

        if (changed)
        {
            _selectionChanged.Raise(EventArgs.Empty);
            Window?.ActiveDesignSurface?.ComboChoiceChanged?.Invoke(this);
        }
    }

    private void UpdateChoiceText()
    {
        var value = SelectedItem ?? string.Empty;
        if (DraftCancelled) { RestoreCancelledText(value); }
        else { Text = value; }
    }

    private static string WriteItems(DesignWriteContext context, IReadOnlyList<string> items) =>
        "[" + string.Join(", ", items.Select(value => CodeWriters.StringLiteral(context, value))) + "]";

    private bool ReadEditable(out bool value)
    {
        value = Editable;
        return _editable.HasValue;
    }
}

