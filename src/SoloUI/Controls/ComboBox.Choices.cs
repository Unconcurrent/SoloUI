using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public partial class ComboBox
{
    private string _prefix = string.Empty;
    private long _typedAt;

    // Command consumers need every accepted user choice, including a repeat of the current value.
    internal Action<string>? ChoiceInvoked { get; set; }

    internal virtual ValueTask ToggleChoices(InvocationContext invocation)
    {
        if (Window is not { } window || Surface?.Host is not { } host || _items.Count == 0)
        {
            return default;
        }

        var opener = Editable ? new PopupOpener(_arrow) : new PopupOpener(this, bounds: () => FieldBounds);
        if (opener.TryToggle(invocation)) { return default; }

        if (_popup is null || _popup.IsDisposed)
        {
            _choices = new ChoiceList(this);
            _popup = new Popup { Controls = [_choices] };
            _popup.Opened += UpdateChevron;
            _popup.Closed += UpdateChevron;
            window.Popups.Add(_popup);
        }

        _popup.GrabsInput = !Editable;
        _popup.DismissOutsideAnchor = Editable ? this : null;
        RefreshChoices();
        var opened = _popup.OpenFrom(opener, this, invocation);
        if (!opened.IsSuccess)
        {
            return invocation.Kind == InvocationKind.Accessibility ? default
                : host.Application.ReportBuiltInFailureAsync(this, opened.Error);
        }

        if (!Editable)
        {
            _choices?.Focus();
        }

        return default;
    }

    private ValueTask UpdateChevron(object sender, EventArgs args)
    {
        _arrow.SetArtwork(_popup is { IsOpen: true } ? "chevron-up" : "chevron-down");
        return default;
    }

    private bool ContainsFieldPoint(PointF position)
    {
        var origin = WindowOrigin;
        return FieldBounds.Contains(position.X - origin.X, position.Y - origin.Y);
    }

    private void RefreshChoices()
    {
        if (_choices is not { } choices || _popup is not { } popup)
        {
            return;
        }

        var completion = ReadActiveCompletion();
        string prefix = completion is { } active ? Text[..active.PrefixLength]
            : Editable && Text != SelectedItem ? Text : string.Empty;
        var indices = new List<int>(_items.Count);
        for (int index = 0; index < _items.Count; index++)
        {
            if (_items[index].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                indices.Add(index);
            }
        }

        var rows = new ChoiceRows(_items, indices.ToArray());
        choices.Items = rows;
        var metrics = EffectiveTheme.Metrics;
        popup.Padding = new Thickness(0, metrics.PopupPadding, 0, metrics.PopupPadding);
        choices.Size = new SizeF(Math.Max(LocalBounds.Width, 120), Math.Max(1, Math.Min(rows.Count, 12)) * metrics.RowHeight);
        if (rows.Count != 0)
        {
            int? focused = completion?.Index ?? _selectedIndex;
            choices.FocusedIndex = focused is int selected ? Math.Max(0, indices.IndexOf(selected)) : 0;
            if (_selectedIndex is int selection && indices.IndexOf(selection) is var selectedRow && selectedRow >= 0)
            {
                choices.Select(selectedRow);
            }
        }
    }

    private bool HandleChoiceKey(Key key)
    {
        if (_popup is { IsOpen: true } popup && _choices is { } choices)
        {
            switch (key)
            {
                case Key.Up or Key.Down when choices.ItemCount > 0:
                    var step = key == Key.Up ? -1 : 1;
                    choices.FocusedIndex = Math.Clamp(choices.FocusedIndex + step, 0, choices.ItemCount - 1);
                    choices.ScrollIntoView(choices.FocusedIndex);
                    return true;
                case Key.Enter or Key.NumpadEnter when choices.FocusedIndex >= 0 && choices.ItemCount > 0:
                    Pick(choices, choices.FocusedIndex);
                    return true;
                case Key.Escape:
                    popup.CloseFor(PopupCloseReason.Escape);
                    return true;
            }
        }

        if (!Editable && _items.Count != 0 && key is Key.Up or Key.Down)
        {
            ChooseItem(Math.Clamp(SelectedIndex + (key == Key.Up ? -1 : 1), 0, _items.Count - 1));
            return true;
        }

        return false;
    }

    private void Pick(ChoiceList list, int row)
    {
        if (_popup is { IsOpen: true } showing && list == _choices && list.Items is ChoiceRows rows &&
            (uint)row < (uint)rows.Count)
        {
            ChooseItem(rows.ItemIndex(row));
            showing.Close();
        }
    }

    private void ChooseItem(int index)
    {
        var items = _items;
        AssignSelection(index);
        if (ReferenceEquals(items, _items) && _selectedIndex == index) { ChoiceInvoked?.Invoke(items[index]); }
    }

    private bool TypeAhead(ReadOnlySpan<char> text, ChoiceList? list)
    {
        if (Editable || text.IsEmpty || text.ContainsAnyInRange('\0', '\u001f') || _items.Count == 0 ||
            Surface?.Host?.Application is not { } application)
        {
            return false;
        }

        long now = application.Timestamp;
        if (application.Time.GetElapsedTime(_typedAt, now) > TimeSpan.FromSeconds(1))
        {
            _prefix = string.Empty;
        }

        _typedAt = now;
        int focused = list?.FocusedIndex ?? SelectedIndex;
        int start = _prefix.Length == 0 ? focused + 1 : Math.Max(0, focused);
        _prefix = string.Concat(_prefix, text);
        for (int offset = 0; offset < _items.Count; offset++)
        {
            int index = (start + offset) % _items.Count;
            if (_items[index].StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (list is null)
                {
                    ChooseItem(index);
                }
                else
                {
                    list.FocusedIndex = index;
                    list.ScrollIntoView(index);
                }
                return true;
            }
        }

        return true;
    }

    private sealed class ChoiceRows(IReadOnlyList<string> items, int[] indices) : ItemSource
    {
        public override int Count => indices.Length;
        public override string GetText(int index) => items[indices[index]];
        internal int ItemIndex(int row) => indices[row];
    }

    private sealed class ChoiceList(ComboBox owner) : ListView
    {
        private RowPress? _press;
        private ChoiceRows? _touchRows;
        private int _touchRow;
        private long _touchId;

        protected override void OnTouchGesture(in TouchGesture gesture)
        {
            if (gesture.Kind != TouchGestures.Tap) { return; }
            var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
            if (gesture.Phase == TouchGesturePhase.Started && _touchId == 0 && RowAt(point) is var row && row >= 0 &&
                Items is ChoiceRows rows)
            {
                _touchId = gesture.ContactId;
                _touchRows = rows;
                _touchRow = row;
            }
            if (_touchId != gesture.ContactId || gesture.Phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled))
            {
                return;
            }
            _touchId = 0;
            var expected = _touchRows;
            _touchRows = null;
            if (gesture.Phase == TouchGesturePhase.Completed && ReferenceEquals(expected, Items) && _touchRow == RowAt(point))
            {
                owner.Pick(this, _touchRow);
            }
        }

        protected override bool DefaultPointerFocusable => !owner.Editable;

        // Every pointer choice needs a matching release, including a rapid retry after a cancelled press.
        private protected override bool ActivateOnDoubleClick => false;

        private protected override void ApplySearchInput(ReadOnlySpan<char> committed) => _ = owner.TypeAhead(committed, this);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            var pending = base.OnPointerDown(e);
            int row = RowAt(e.GetPosition(this));
            _press = e.Button == PointerButton.Left && row >= 0 && Surface is { Host: { } host } surface &&
                surface.Router.HasPointerGesture(e) && Items is ChoiceRows rows
                ? new RowPress(rows, row, host, e.Gesture)
                : null;
            return pending;
        }

        protected override ValueTask OnPointerUp(PointerEventArgs e)
        {
            if (e.Button != PointerButton.Left)
            {
                return base.OnPointerUp(e);
            }

            var press = _press;
            _press = null;
            if (!e.OutsideSurface && press is { } candidate && candidate.Rows == Items && candidate.Row == RowAt(e.GetPosition(this)) &&
                Surface is { } surface && surface.Host == candidate.Host &&
                candidate.Gesture == e.Gesture && surface.Router.HasPointerGesture(e))
            {
                e.Handled = true;
                owner.Pick(this, candidate.Row);
                return default;
            }

            return base.OnPointerUp(e);
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (e.Modifiers == KeyModifiers.None && owner.HandleChoiceKey(e.Key))
            {
                e.Handled = true;
                return default;
            }

            return base.OnKeyDown(e);
        }

        protected override ValueTask<bool> PerformDescriptionRecordActionCoreAsync(int index, ControlAction action, string? value)
            => base.PerformDescriptionRecordActionCoreAsync(index,
                action == ControlAction.Select ? ControlAction.Invoke : action, value);

        protected override ValueTask OnItemActivated(ItemEventArgs e)
        {
            owner.Pick(this, e.Index);
            return default;
        }

        private readonly record struct RowPress(ChoiceRows Rows, int Row, WindowHost Host, int Gesture);
    }
}
