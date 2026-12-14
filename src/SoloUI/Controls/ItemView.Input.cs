using System.Drawing;
using System.Text;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <content>
/// Input: click, Ctrl+Click and Shift+Click; the arrow, Home, End and page keys with Shift to extend and Ctrl to move focus
/// only; Space; Ctrl+A; Ctrl+C copying the selected rows as text; Enter and double click activating; the wheel, in lines or
/// exact amounts, passing on what the rows cannot scroll; and typed text, as the input method commits it, jumping to the
/// next item starting with it. The search asks the source in batches across dispatcher turns, so even ten million items
/// never stop the window; a source with an index answers each batch from it.
/// </content>
public abstract partial class ItemView
{
    // Section 20: text typed within this many milliseconds of the last forms one prefix.
    private const long _typeAheadMilliseconds = 1000;

    // Items one search step asks the source about, before letting other work run.
    private const int _searchBatch = 4096;

    private readonly StringBuilder _typed = new();
    private long _typedAt;
    private string _searchPrefix = string.Empty;
    private int _searchAt;
    private int _searchRemaining;
    private bool _searchPosted;
    private Action? _searchStep;
    private ItemTouch? _itemTouch;

    private readonly record struct ItemTouch(long Contact, ItemSource Source, int Binding, int Order, int Content, int Row,
        long? Key, bool Command);

    /// <summary>Gets the text of a row as Ctrl+C copies it; tables join their cells with tabs.</summary>
    private protected virtual string CopyText(int index, ItemSource source) => source.GetText(index);

    /// <summary>Scrolls a wide view sideways by <paramref name="delta"/>, returning how far it moved; lists do not.</summary>
    private protected virtual double ScrollColumnsBy(double delta) => 0;

    private protected virtual bool IsItemTapCommand(int row, PointF point) => false;

    private protected virtual void InvokeItemTapCommand(int row) { }

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => TouchGestures.Tap | TouchGestures.Pan;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Kind != TouchGestures.Tap) { return; }
        var origin = WindowOrigin;
        var point = new PointF(gesture.Position.X - origin.X, gesture.Position.Y - origin.Y);
        var row = RowAt(point);
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            RememberItemTouch(gesture.ContactId, row, point);
            return;
        }
        if (_itemTouch is not { } press || press.Contact != gesture.ContactId ||
            gesture.Phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)) { return; }
        _itemTouch = null;
        if (gesture.Phase != TouchGesturePhase.Completed || !MatchesItemTouch(in press, row)) { return; }
        if (IsItemTapCommand(row, point) != press.Command) { return; }
        if (press.Command)
        {
            InvokeItemTapCommand(row);
            return;
        }
        _ = Focus();
        if (!MatchesItemTouch(in press, row)) { return; }
        CancelSearch();
        ApplyChoice(row, toggle: false, extend: false);
    }

    private void RememberItemTouch(long contact, int row, PointF point)
    {
        if (_itemTouch is not null || row < 0 || Source is not { } source) { return; }
        int binding = SourceRevision;
        int order = source.OrderVersion;
        int content = source.ContentVersion;
        long? key = TryGetKey(row, out long stable) ? stable : null;
        if (SourceRevision == binding && ReferenceEquals(Source, source) && source.OrderVersion == order)
        {
            _itemTouch = new(contact, source, binding, order, content, row, key, IsItemTapCommand(row, point));
        }
    }

    private bool MatchesItemTouch(in ItemTouch press, int row)
    {
        if (row < 0 || press.Binding != SourceRevision || !ReferenceEquals(press.Source, Source) || !CanTakeInput) { return false; }
        bool same = press.Key is { } original ? TryGetKey(row, out long current) && current == original :
            row == press.Row && press.Source.OrderVersion == press.Order && press.Source.ContentVersion == press.Content;
        return same && press.Binding == SourceRevision && CanTakeInput;
    }

    internal override bool SupportsTouchPanMomentum => true;

    internal override PointF ConsumeTouchPan(PointF amount)
    {
        double y = amount.Y == 0 ? 0 : ScrollRowsBy(amount.Y);
        double x = amount.X == 0 ? 0 : ScrollColumnsBy(amount.X);
        return new(Scroll.Remaining(amount.X, amount.X, x, 1), Scroll.Remaining(amount.Y, amount.Y, y, 1));
    }

    private protected virtual bool ActivateOnDoubleClick => true;

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var row = RowAt(e.GetPosition(this));
        if (row < 0 || e.Button != PointerButton.Left)
        {
            return default;
        }

        CancelSearch();
        if (e.ClickCount >= 2 && ActivateOnDoubleClick)
        {
            return ActivateItemAsync(row);
        }

        ApplyChoice(row, toggle: (e.Modifiers & KeyModifiers.Control) != 0, extend: (e.Modifiers & KeyModifiers.Shift) != 0);
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        HoverRow = RowAt(e.GetPosition(this));
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ConsumeItemWheel(e);
        return default;
    }

    internal bool ConsumeItemWheel(WheelEventArgs e, DesignSurface? design = null, int route = 0)
    {
        var identity = design is null ? default : ReadViewportIdentity();
        var area = RowArea;
        float unitX = e.UnitSize(RowHeight, area.Width);
        float unitY = e.UnitSize(RowHeight, area.Height);
        double wantedX = unitX > 0 ? e.DeltaX * (double)unitX : 0;
        double wantedY = unitY > 0 ? e.DeltaY * (double)unitY : 0;
        if (wantedX == 0 && wantedY == 0)
        {
            return true;
        }

        var movedY = wantedY == 0 ? 0 : ScrollRowsBy(wantedY);
        if (design is not null && !CanContinueViewportWheel(design, route, identity)) { return false; }
        var movedX = wantedX == 0 ? 0 : ScrollColumnsBy(wantedX);
        e.ConsumeScroll(
            Scroll.Remaining(e.DeltaX, wantedX, movedX, unitX),
            Scroll.Remaining(e.DeltaY, wantedY, movedY, unitY));
        return design is null || CanContinueViewportWheel(design, route, identity);
    }

    private bool CanContinueViewportWheel(DesignSurface design, int route, ViewportIdentity identity) =>
        ReferenceEquals(Window?.ActiveDesignSurface, design) && CanTakeInput && Surface?.Router.IsCurrent(route) == true &&
        identity == ReadViewportIdentity();

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var expected = CursorState;
        var count = ItemCount;
        if (count == 0 || IsDisposingOrDisposed || CursorState != expected)
        {
            return default;
        }

        var control = (e.Modifiers & KeyModifiers.Control) != 0;
        var target = NavigationTarget(e.Key, count);
        if (IsDisposingOrDisposed || CursorState != expected) { return default; }
        if (target >= 0)
        {
            CancelSearch();
            if (control)
            {
                // Ctrl moves the focus only.
                FocusedIndex = target;
            }
            else
            {
                ApplyChoice(target, toggle: false, extend: (e.Modifiers & KeyModifiers.Shift) != 0);
            }

            e.Handled = true;
            return default;
        }

        switch (e.Key)
        {
            case Key.Space when FocusedIndex >= 0 && (e.Modifiers & ~KeyModifiers.Control) == KeyModifiers.None:
                ApplyChoice(FocusedIndex, toggle: control, extend: false);
                e.Handled = true;
                return default;
            case Key.A when e.Modifiers == KeyModifiers.Control && SelectionMode == SelectionMode.Multiple:
                SelectAll();
                e.Handled = true;
                return default;
            case Key.C when e.Modifiers == KeyModifiers.Control:
                CopySelection();
                e.Handled = true;
                return default;
            case Key.Enter when FocusedIndex >= 0 && e.Modifiers == KeyModifiers.None:
                e.Handled = true;
                return ActivateItemAsync(FocusedIndex);
            default:
                return default;
        }
    }

    private protected virtual int NavigationTarget(Key key, int count)
    {
        var height = RowHeight;
        var page = height <= 0 ? 1 : Math.Max(1, (int)(RowArea.Height / height) - 1);
        var current = Math.Max(0, FocusedIndex);
        return key switch
        {
            Key.Up => Math.Max(0, current - 1),
            Key.Down => FocusedIndex < 0 ? 0 : Math.Min(count - 1, current + 1),
            Key.Home => 0,
            Key.End => count - 1,
            Key.PageUp => Math.Max(0, current - page),
            Key.PageDown => Math.Min(count - 1, current + page),
            _ => -1,
        };
    }

    private sealed class SearchInput(ItemView view) : TextInputPart
    {
        protected override TextInputRequest GetTextInputRequest()
        {
            var row = view.FocusedIndex >= 0 && view.FocusedIndex < view.ItemCount ? view.RowBounds(view.FocusedIndex) : view.RowArea;
            return new TextInputRequest(row, string.Empty, 0, 0, IsPassword: false);
        }

        protected override void ApplyTextInput(in TextInputEdit edit)
        {
            view.ApplySearchInput(edit.Committed);
        }
    }

    private protected virtual void ApplySearchInput(ReadOnlySpan<char> committed)
    {
        if (!committed.IsEmpty)
        {
            TypeAhead(committed);
        }
    }

    /// <summary>Ends a type-ahead search still running, as a click, a navigation key or a new source does.</summary>
    private protected void CancelSearch()
    {
        _searchRemaining = 0;
    }

    private void CopySelection()
    {
        if (Source is not { } source || SelectedCount == 0 || Window?.Host?.Application is not { } application)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var run in SelectedRanges)
        {
            for (var index = run.Start; index < run.End && index < source.Count; index++)
            {
                if (text.Length > 0)
                {
                    text.Append('\n');
                }

                text.Append(CopyText(index, source));
            }
        }

        // A clipboard another program holds leaves it as it was; copying has nothing else to undo.
        _ = application.Platform.Services.SetClipboardText(text.ToString());
    }

    // Typed text builds a prefix; the next item starting with it, from the focused one on, becomes the selection.
    private void TypeAhead(ReadOnlySpan<char> committed)
    {
        if (Source is not { Count: > 0 } source || Window?.Host?.Application is not { } application)
        {
            return;
        }

        var now = application.Timestamp;
        var limit = application.Time.TimestampFrequency * _typeAheadMilliseconds / 1000;
        if (now - _typedAt > limit)
        {
            _typed.Clear();
        }

        _typedAt = now;
        var first = _typed.Length == 0;
        _typed.Append(committed);

        // A new letter searches from the next item; a longer prefix first checks the focused one again.
        _searchPrefix = _typed.ToString();
        _searchAt = first ? (FocusedIndex + 1) % source.Count : Math.Max(0, FocusedIndex);
        _searchRemaining = source.Count;

        // Edge case: a step is already posted for the previous prefix; it goes on with this one, so one search runs.
        if (!_searchPosted)
        {
            SearchStep();
        }
    }

    // One batch of the search; the rest runs in later dispatcher turns, after input and painting.
    private void SearchStep()
    {
        _searchPosted = false;
        if (_searchRemaining <= 0 || Source is not { Count: > 0 } source || IsDisposingOrDisposed
            || Window?.Host?.Application is not { } application)
        {
            _searchRemaining = 0;
            return;
        }

        var count = source.Count;
        var at = _searchAt % count;
        var batch = Math.Min(Math.Min(_searchBatch, _searchRemaining), count - at);
        var found = source.FindPrefix(_searchPrefix, at, batch);
        if (found >= 0 && found < count)
        {
            _searchRemaining = 0;
            Select(found);
            return;
        }

        _searchAt = (at + batch) % count;
        _searchRemaining -= batch;
        if (_searchRemaining > 0)
        {
            // One step is posted at a time; a newer prefix continues in it.
            _searchPosted = true;
            application.Dispatcher.Post(_searchStep ??= SearchStep);
        }
    }
}
