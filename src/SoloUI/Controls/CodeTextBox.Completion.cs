using SoloUI.Input;

namespace SoloUI.Controls;

public sealed partial class CodeTextBox
{
    private Popup? _popup;
    private CompletionList? _list;
    private Panel? _choices;
    private Label? _memberHelp;
    private ScrollView? _helpView;

    private void DescribeMember()
    {
        if (_memberHelp == null || _list == null || Analysis is not { } result ||
            (uint)_list.FocusedIndex >= result.Completions.Count) return;
        var item = result.Completions[_list.FocusedIndex];
        if (_helpView != null) _helpView.ScrollOffset = default;
        _memberHelp.Text = string.Join("\n\n", new[] { item.Signature ?? item.Label, item.Documentation }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private void ShowChoices(IReadOnlyList<CodeCompletion> items)
    {
        var caret = Editing.CaretBounds;
        if (Window is not { } window || !caret.IntersectsWith(EntryBounds)) return;
        if (_popup == null)
        {
            _list = new CompletionList(this) { Dock = Edges.Fill };
            _list.SelectionChanged += (_, _) => { DescribeMember(); return default; };
            _memberHelp = new Label { Padding = new(10, 6), Wrapping = SoloUI.Text.TextWrapping.Wrap };
            _helpView = new ScrollView { Dock = Edges.Right, Size = new(386, 0), Content = _memberHelp };
            _choices = new Panel { Controls = [_helpView, _list] };
            _popup = new Popup { GrabsInput = false, DismissOutsideAnchor = this, Controls = [_choices] };
            window.Popups.Add(_popup);
        }
        if (_list is not { } list || _choices == null || _memberHelp == null || _helpView == null) return;
        bool details = items.Any(item => item.Signature != null || item.Documentation != null);
        _helpView.Visible = details;
        _memberHelp.Font = list.Font = Font;
        list.Items = new Suggestions(items);
        int rows = details ? 10 : Math.Min(items.Count, 9);
        _choices.Size = new(details ? 806 : 320, rows * EffectiveTheme.Metrics.RowHeight);
        list.Select(0);
        list.ScrollIntoView(0);
        DescribeMember();
        _ = _popup.Open(this, caret, PopupSide.Below, PopupAlignment.Start);
    }

    private void Accept(int index)
    {
        if (_popup is not { IsOpen: true } || _request is not { } request || !Current(request) ||
            !HasKeyboardFocus || ReadOnly || Analysis is not { } result || (uint)index >= result.Completions.Count) return;
        var edit = result.Completions[index];
        _popup.Close();
        if (!Current(request) || !HasKeyboardFocus || ReadOnly) return;
        if (edit.Start < 0 || edit.Length < 0 || edit.Start > request.Text.Length - edit.Length) return;
        _editingCompletion = true;
        try { Editing.ReplaceRange(edit.Start, edit.Length, edit.InsertText, grouped: false); }
        finally { _editingCompletion = false; }
        if (Current(request)) Request(false);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (Editing.HasPreedit) return base.OnKeyDown(e);
        if (e.Key == Key.Space && e.Modifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            e.Handled = true;
            RequestCompletion();
        }
        else if (e.Modifiers == KeyModifiers.None && e.Key == Key.Escape && _request?.Complete == true)
        {
            e.Handled = true;
            Request(false);
        }
        else if (e.Modifiers == KeyModifiers.None && _popup is { IsOpen: true } && _list is { } list)
        {
            if (e.Key is Key.Up or Key.Down)
            {
                e.Handled = true;
                int index = Math.Clamp(list.FocusedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.ItemCount - 1);
                list.Select(index);
                list.ScrollIntoView(index);
            }
            if (e.Key is Key.Tab or Key.Enter or Key.NumpadEnter)
            {
                e.Handled = true;
                Accept(list.FocusedIndex);
            }
        }
        if (!e.Handled && HandleCodeKey(e.Key, e.Modifiers)) e.Handled = true;
        return e.Handled ? default : base.OnKeyDown(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        CancelHover();
        if (_request?.Complete == true) Request(false);
        return base.OnWheel(e);
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        CancelHover();
        if (_request?.Complete == true) Request(false);
        return base.OnPointerDown(e);
    }

    private sealed class Suggestions(IReadOnlyList<CodeCompletion> entries) : ItemSource
    {
        public override int Count => entries.Count;
        public override string GetText(int index)
        {
            var item = entries[index];
            return item.Kind == null ? item.Label :
                $"{item.Kind,-9} {item.Label,-17} {item.Annotation} {item.Type}".TrimEnd();
        }
    }

    private sealed class CompletionList(CodeTextBox owner) : ListView
    {
        private (ItemSource? Items, int Index, int Gesture)? _press;
        protected override bool DefaultPointerFocusable => false;
        private protected override bool ActivateOnDoubleClick => false;

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            _press = e.Button == PointerButton.Left ? (Items, RowAt(e.GetPosition(this)), e.Gesture) : null;
            return base.OnPointerDown(e);
        }

        protected override ValueTask OnPointerUp(PointerEventArgs e)
        {
            var press = _press;
            _press = null;
            if (!e.OutsideSurface && e.Button == PointerButton.Left && press is { } down && down.Items == Items &&
                down.Gesture == e.Gesture && down.Index == RowAt(e.GetPosition(this)) && Surface?.Router.HasPointerGesture(e) == true)
            {
                e.Handled = true;
                owner.Accept(down.Index);
                return default;
            }
            return base.OnPointerUp(e);
        }

        protected override ValueTask OnItemActivated(ItemEventArgs e)
        {
            owner.Accept(e.Index);
            return default;
        }
    }
}
