using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>What a table's in-place editor offers it: its text, an error to show, and whether it is busy saving.</summary>
internal interface ICellEditor
{
    string Text { get; set; }

    string? ErrorText { get; set; }

    bool IsBusy { get; set; }
}

/// <content>
/// In-place editing: one real editor control over the edited cell. F2 or typed text starts editing the focused cell;
/// Enter saves and moves down, Tab saves and moves to the next cell, Escape cancels, and focus leaving the table or a
/// press outside the editor saves. An edit belongs to its record, by key when the source has keys, and to its column:
/// inserts and removals move it with its row, a reset finds its row again by key, and removing its row or column, a
/// reset without keys, a new source or disposal ends it. The editor stays over its cell while scrolling and is hidden
/// while the cell is out of view. While the source saves it stays open and busy; a failed save shows as its error.
/// </content>
public partial class TableView
{
    private EditSession? _edit;
    private int _focusedColumn;

    /// <summary>Gets whether a cell is being edited.</summary>
    public bool IsEditing => _edit is not null;

    /// <summary>Gets or sets the column editing starts in, which Left and Right move.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Not the position of a column.</exception>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public int FocusedColumn
    {
        get => _focusedColumn;
        set
        {
            ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
            if (value < 0 || (value >= _columns.Count && _columns.Count > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Not the position of a column.");
            }

            _focusedColumn = value;
            Invalidate(Affects.Paint);
        }
    }

    /// <summary>Gets or sets what makes the editor control, which must offer the cell editor contract.</summary>
    internal Func<Control>? EditorFactory { get; set; }

    internal bool HasOpenCellEditor => _edit is not null;

    /// <summary>Starts editing the focused cell, as F2 does.</summary>
    /// <returns>True when an editor opened.</returns>
    /// <exception cref="ObjectDisposedException">The table is disposed.</exception>
    public bool BeginEdit()
    {
        ObjectDisposedException.ThrowIf(IsDisposingOrDisposed, this);
        return BeginEdit(FocusedIndex, _focusedColumn, typed: null);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_edit is not null)
        {
            if (e.Modifiers != KeyModifiers.None)
            {
                return default;
            }

            switch (e.Key)
            {
                case Key.Enter:
                    e.Handled = true;
                    return CommitAsync(rowStep: 1, columnStep: 0);
                case Key.Tab:
                    e.Handled = true;
                    return CommitAsync(rowStep: 0, columnStep: 1);
                case Key.Escape:
                    e.Handled = true;
                    EndEdit();
                    return default;
                default:
                    return default;
            }
        }

        if (HandleHeaderKey(e))
        {
            e.Handled = true;
            return default;
        }

        if (KeyboardHeader is not null) { return default; }

        if (e.Modifiers == KeyModifiers.None && _columns.Count > 0)
        {
            switch (e.Key)
            {
                case Key.F2:
                    e.Handled = BeginEdit();
                    return default;
                case Key.Left:
                    FocusedColumn = Math.Max(0, _focusedColumn - 1);
                    e.Handled = true;
                    return default;
                case Key.Right:
                    FocusedColumn = Math.Min(_columns.Count - 1, _focusedColumn + 1);
                    e.Handled = true;
                    return default;
                default:
                    break;
            }
        }

        return base.OnKeyDown(e);
    }

    /// <summary>Typed text starts editing the focused cell with it, where cells can be edited; otherwise it searches.</summary>
    private protected override void ApplySearchInput(ReadOnlySpan<char> committed)
    {
        if (KeyboardHeader is not null) { return; }
        if (_edit is null && !committed.IsEmpty
            && BeginEdit(FocusedIndex, _focusedColumn, committed.ToString()))
        {
            return;
        }

        base.ApplySearchInput(committed);
    }

    /// <summary>Saves an edit when keyboard focus leaves the table.</summary>
    internal override void FocusLeft()
    {
        ClearHeaderFocus();
        if (_edit is { IsBusy: false })
        {
            SetterEvents.Raise(this, static table => table.CommitAsync(rowStep: 0, columnStep: 0));
        }
    }

    private protected override void RowsScrolled() => ArrangeEditor();

    private (EditSession Edit, bool Remove)? _sourceEditorUpdate;

    private protected override void ItemsReordered() => ItemsReset();

    private protected override void ItemsInserted(int index, int count)
    {
        if (_edit is { } edit && edit.Row >= index)
        {
            edit.Row += count;
            ScheduleEditorUpdate(edit);
        }
    }

    private protected override void ItemsRemoved(int index, int count)
    {
        if (_edit is not { } edit || edit.Row < index)
        {
            return;
        }

        // Edge case: the edited record itself left; its edit has nowhere to go.
        if (edit.Row < index + count)
        {
            ScheduleEditorUpdate(edit, remove: true);
            return;
        }

        edit.Row -= count;
        ScheduleEditorUpdate(edit);
    }

    private protected override void ItemsReset()
    {
        RefreshSourceState();
        if (_edit is not { } edit)
        {
            return;
        }

        // A reset keeps the edit only where the record can be found again by its key.
        if (edit.Keyed && _source is { } source && source.IndexOfKey(edit.Key) is var row and >= 0 && row < ItemCount)
        {
            edit.Row = row;
            ScheduleEditorUpdate(edit);
            return;
        }

        ScheduleEditorUpdate(edit, remove: true);
    }

    private void ScheduleEditorUpdate(EditSession edit, bool remove = false)
    {
        // Do not invoke editor or control callbacks while another view is still projecting the old order.
        if (_sourceEditorUpdate is { Remove: true } pending && pending.Edit == edit) { return; }
        _sourceEditorUpdate = (edit, remove);
    }

    private void PublishEditorUpdate()
    {
        var pending = _sourceEditorUpdate;
        _sourceEditorUpdate = null;
        if (pending is not { } update || _edit != update.Edit) { return; }
        if (update.Remove) { EndEdit(); }
        else { ArrangeEditor(); }
    }

    // A press outside the editor saves the edit first, and it takes the press; otherwise rows handle it.
    private ValueTask EditorPointerDown(PointerEventArgs e)
    {
        if (_edit is { } edit && !edit.Editor.Bounds.Contains(e.GetPosition(this)))
        {
            e.Handled = true;
            return CommitAsync(rowStep: 0, columnStep: 0);
        }

        return base.OnPointerDown(e);
    }

    private bool BeginEdit(int row, int column, string? typed)
    {
        if (_edit is not null || _source is not { } source || row < 0 || row >= ItemCount
            || column < 0 || column >= _columns.Count)
        {
            return false;
        }

        var selected = _columns[column];
        if (selected.Binding is { } bound)
        {
            return BeginTypedEdit(source, selected, bound, row, typed);
        }

        if (!source.UsesPositionalColumns || EditorFactory is not { } factory) { return false; }
        var editor = factory();
        if (editor is not ICellEditor cell)
        {
            editor.Dispose();
            throw new InvalidOperationException("The editor control does not offer the cell editor contract.");
        }

        cell.Text = typed ?? source.GetCell(row, column);
        return ShowEditor(new EditSession(editor, cell, null, selected, row, source.HasKeys, source.HasKeys ? source.GetKey(row) : 0));
    }

    private bool BeginTypedEdit(TableSource source, TableColumn column, ColumnBinding binding, int row, string? typed)
    {
        var key = source.GetKey(row);
        if (binding.CreateDraft(key) is not { } draft) { return false; }
        var editor = draft.Control;
        if (typed is not null)
        {
            if (editor is not TextField field)
            {
                editor.Dispose();
                return false;
            }
            field.Text = typed;
        }

        var position = source.IndexOfKey(key);
        if (_edit is not null || IsDisposingOrDisposed || _source != source || column.Table != this ||
            column.Binding != binding || (uint)position >= (uint)source.Count)
        {
            editor.Dispose();
            return false;
        }
        return ShowEditor(new EditSession(editor, null, draft, column, position, true, key));
    }

    private bool ShowEditor(EditSession edit)
    {
        var editor = edit.Editor;
        _edit = edit;
        ClearHeaderFocus();
        ScrollIntoView(edit.Row);
        if (_edit != edit) { return false; }
        AddPart(editor, above: true);
        if (_edit != edit) { return false; }
        Invalidate(Affects.Measure);
        _ = editor.Focus();
        return true;
    }

    // The editor covers its cell while the whole row is in view and the cell meets the rows area; otherwise it is arranged
    // empty, keeping its focus and text.
    private void ArrangeEditor()
    {
        if (_edit is not { } edit)
        {
            return;
        }

        var column = _columns.IndexOf(edit.Column);
        var area = RowArea;
        var row = RowBounds(edit.Row);
        edit.Editor.Arrange(ReadEditorSlot(area, row, column < 0 ? null : ColumnStart(column), edit.Column.Width));
    }

    private static RectangleF ReadEditorSlot(RectangleF area, RectangleF row, float? left, float width)
    {
        if (left is { } x && row.Top >= area.Top && row.Bottom <= area.Bottom)
        {
            var cell = new RectangleF(x, row.Y, width, row.Height);
            if (cell.Right > area.X && cell.X < area.Right) { return RectangleF.Intersect(cell, area); }
        }
        return new(area.X, area.Y, 0, 0);
    }

    // Closes the editor without saving, returning focus to the table.
    private void EndEdit(bool cancelDraft = true, bool restoreFocus = true)
    {
        if (_edit is not { } edit)
        {
            return;
        }

        _edit = null;
        _sourceEditorUpdate = null;
        var refocus = restoreFocus && edit.Editor.IsFocused;
        var attachment = Attachment;
        var failures = default(CleanupFailures);
        if (cancelDraft && edit.Draft is { } draft && !edit.IsBusy)
        {
            failures.Capture(draft, static current => current.Cancel());
        }
        if (edit.Editor.Parent == this)
        {
            failures.Capture((Table: this, edit.Editor), static state => state.Table.RemovePart(state.Editor));
        }
        failures.Capture(edit.Editor, static editor => editor.Dispose());
        if (refocus && Attachment == attachment && _edit is null && !IsDisposingOrDisposed)
        {
            failures.Capture(this, static table => table.Focus());
        }
        failures.ThrowIfAny();
    }

    private async ValueTask CommitAsync(int rowStep, int columnStep)
    {
        if (_edit is not { } edit || edit.IsBusy || _source is not { } source)
        {
            return;
        }

        var column = _columns.IndexOf(edit.Column);
        if (column < 0 || edit.Row >= ItemCount)
        {
            EndEdit();
            return;
        }

        edit.SetBusy(true);
        Result<Exception> saved;
        try
        {
            edit.SetError(string.Empty);
            if (_edit != edit) { return; }
            saved = await (edit.Draft is { } draft
                ? draft.SaveAsync(() => _edit == edit)
                : source.SetCellAsync(edit.Row, column, edit.Cell?.Text ?? string.Empty));
        }
        finally
        {
            // Edge case: the edit ended meanwhile and its editor is gone; nothing of it is touched again.
            if (_edit == edit)
            {
                edit.SetBusy(false);
            }
        }

        if (_edit != edit)
        {
            return;
        }

        if (!saved.IsSuccess)
        {
            edit.SetError(saved.Error.Message);
            return;
        }

        FinishSavedEdit(edit, source, rowStep, columnStep);
    }

    private void FinishSavedEdit(EditSession edit, TableSource source, int rowStep, int columnStep)
    {
        var attachment = Attachment;
        var orderVersion = source.OrderVersion;
        var binding = edit.Column.Binding;
        EndEdit(cancelDraft: false);
        if (IsDisposingOrDisposed || Attachment != attachment || _source != source || _edit is not null ||
            edit.Column.Table != this || edit.Column.Binding != binding)
        {
            return;
        }

        // An editor's detach callback can update the order after the write has succeeded.
        var row = edit.Keyed ? source.IndexOfKey(edit.Key) : source.OrderVersion == orderVersion ? edit.Row : -1;
        if ((uint)row >= (uint)ItemCount) { return; }
        var column = _columns.IndexOf(edit.Column);
        ForgetRows(row, 1);
        if (rowStep != 0)
        {
            Select(Math.Min(ItemCount - 1, row + rowStep));
            return;
        }

        if (columnStep != 0 && column >= 0)
        {
            // Tab goes on to the next cell, wrapping to the next row's first cell.
            var nextColumn = column + 1;
            var nextRow = row;
            if (nextColumn >= _columns.Count)
            {
                nextColumn = 0;
                nextRow++;
            }

            if (nextRow < ItemCount)
            {
                _focusedColumn = nextColumn;
                Select(nextRow);
                _ = BeginEdit(nextRow, nextColumn, typed: null);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        _sortBeforeSourceChange = null;
        ClearHeaderFocus();
        _sortGeneration++;
        var failures = default(CleanupFailures);
        failures.Capture(this, static table => table.EndEdit(restoreFocus: false));
        failures.Capture(window, base.OnDetached);
        failures.ThrowIfAny();
    }

    // One edit: its editor, the column it edits and the record, followed by position and found again by key.
    private sealed class EditSession(
        Control editor, ICellEditor? cell, TypedCellDraft? draft, TableColumn column, int row, bool keyed, long key)
    {
        private bool _saving;

        public Control Editor { get; } = editor;

        public ICellEditor? Cell { get; } = cell;

        public TypedCellDraft? Draft { get; } = draft;

        public bool IsBusy => _saving || Cell?.IsBusy == true || Draft?.IsBusy == true;

        public TableColumn Column { get; } = column;

        public int Row { get; set; } = row;

        public bool Keyed { get; } = keyed;

        public long Key { get; } = key;

        public void SetError(string message)
        {
            if (Cell is { } legacy) { legacy.ErrorText = message.Length == 0 ? null : message; }
            else { Draft?.SetError(message); }
        }

        public void SetBusy(bool busy)
        {
            _saving = busy;
            if (Cell is { } legacy) { legacy.IsBusy = busy; }
        }
    }
}
