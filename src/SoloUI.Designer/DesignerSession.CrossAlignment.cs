using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _crossAlignmentMember =
        StackPanel.DesignInfo.Members.Single(static member => member.Name == nameof(StackPanel.CrossAlignment));
    private CrossAlignmentRow? _crossAlignmentRow;
    private CrossAlignmentReadout? _crossAlignmentReadout;

    private CrossAlignmentDraft? ReadCrossAlignmentDraft(object owner, DesignMember member, IDesignValue entry) =>
        ReferenceEquals(member, _crossAlignmentMember) && owner is StackPanel stack ? new(this, stack, entry) : null;

    private bool TryAddCrossAlignmentRow(object owner, DesignMember member, StackPanel section)
    {
        if (!ReferenceEquals(member, _crossAlignmentMember) || owner is not StackPanel stack) { return false; }
        _crossAlignmentReadout = new(this, stack, section);
        if (!_catalog.UsesStockNullableAlignmentEditor) { return false; }
        _crossAlignmentRow = new(this, new(this, stack, (IDesignValue)member), section);
        return true;
    }

    private void OnInspectorStackCrossAlignmentChanged(StackPanel stack)
    {
        if (!ReferenceEquals(_selected, stack)) { return; }
        _crossAlignmentRow?.Refresh();
        _crossAlignmentReadout?.Refresh();
    }

    private static void ChangeCrossAlignment(StackPanel stack, IDesignValue entry, Alignment? value, bool reset)
    {
        int attachment = stack.Attachment;
        Alignment? expected = reset ? null : value;
        int revision = stack.CrossAlignmentRevision + (stack.CrossAlignment == expected ? 0 : 1);
        if (reset) { entry.Reset(stack); }
        else { entry.SetValue(stack, value); }
        if (stack.Attachment != attachment) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (stack.CrossAlignment != expected || stack.CrossAlignmentRevision != revision)
        {
            throw new StaleHistoryException("The application changed the cross alignment during the edit.");
        }
    }

    private sealed class CrossAlignmentDraft
    {
        private readonly DesignerSession _session;

        internal CrossAlignmentDraft(DesignerSession session, StackPanel stack, IDesignValue entry)
        {
            _session = session;
            Stack = stack;
            Entry = entry;
            Attachment = stack.Attachment;
            _observed = Read();
        }

        internal StackPanel Stack { get; }
        private IDesignValue Entry { get; }
        private int Attachment { get; }
        private CrossBasis _observed;

        internal CrossBasis Read() => new(Stack.CrossAlignmentRevision, Stack.CrossAlignment,
            (Alignment?)_session._document.Declaration(Stack, _crossAlignmentMember)?.Value);

        internal bool CheckOwner(Action<string> showError)
        {
            if (Stack.Attachment == Attachment) { return true; }
            showError(_retiredObjectMessage);
            return false;
        }

        internal bool Admit(Action<string> showError)
        {
            if (!CheckOwner(showError)) { return false; }
            var current = Read();
            if (_observed == current) { return true; }
            _observed = current;
            showError("The live cross alignment changed. Apply again to continue.");
            return false;
        }

        internal bool Commit(Control row, StackPanel section, Action<string> showError, Alignment? value, bool reset)
        {
            if (!CheckOwner(showError)) { return false; }
            bool accepted = _session.EditValue(Stack, _crossAlignmentMember, Entry, row, section, showError,
                () => ChangeCrossAlignment(Stack, Entry, value, reset));
            if (accepted) { _observed = Read(); }
            return accepted;
        }
    }

    private readonly record struct CrossBasis(int Revision, Alignment? Live, Alignment? Saved);

    private sealed class CrossAlignmentRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly CrossAlignmentDraft _draft;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyCrossAlignment", HorizontalAlignment = Alignment.Start };
        private readonly Label _saved = new() { Name = "CrossAlignmentSaved", Visible = false };
        private readonly Label _error = new() { Name = "CrossAlignmentError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (Alignment Value, MenuItem Item)[] _items;
        private readonly MenuItem _defaultChoice;
        private OpenCrossChoice? _opened;

        internal CrossAlignmentRow(DesignerSession session, CrossAlignmentDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            _choice.OpenChoices = Open;
            _items = Enum.GetValues<Alignment>().Select(value => (value, AddChoice(value))).ToArray();
            _defaultChoice = AddDefaultChoice(_choice, "Use child alignment", () => Choose(null));
            Controls.Add(new Label { Text = "Cross alignment" });
            Controls.Add(_choice);
            Controls.Add(_saved);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_draft.Stack, this, _section)) { return; }
            var basis = _draft.Read();
            _choice.Text = NameFor(basis.Live);
            _saved.Visible = basis.Live != basis.Saved;
            if (_saved.Visible) { _saved.Text = "Saved: " + NameFor(basis.Saved); }
            foreach (var (value, item) in _items) { item.Checked = value == basis.Live; }
            _defaultChoice.Checked = basis.Live is null;
        }

        private static string NameFor(Alignment? value) => value?.ToString() ?? "Use child alignment";

        private MenuItem AddChoice(Alignment value)
        {
            var item = new MenuItem(value.ToString());
            item.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !_session.CanEdit(_draft.Stack, this, _section, ShowError, _crossAlignmentMember) ||
                !_draft.CheckOwner(ShowError)) { return default; }
            Refresh();
            var basis = _draft.Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(Alignment? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } pending ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, pending.Popup)) { return default; }
            if (pending.Basis != _draft.Read())
            {
                ShowError("The live cross alignment changed. Open the choices again.");
                return default;
            }
            _ = _draft.Commit(this, _section, ShowError, value, reset: !value.HasValue);
            Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct OpenCrossChoice(Popup Popup, CrossBasis Basis);
    }

    private sealed class CrossAlignmentReadout : Label
    {
        private readonly DesignerSession _session;
        private readonly StackPanel _stack;
        private readonly StackPanel _section;
        private CrossLayout? _shown;

        internal CrossAlignmentReadout(DesignerSession session, StackPanel stack, StackPanel section)
        {
            _session = session;
            _stack = stack;
            _section = section;
            Name = "StackCrossAlignmentSettled";
            Wrapping = TextWrapping.Wrap;
            section.Controls.Add(this);
            Refresh();
        }

        internal bool NeedsRefresh => _session.IsInspectorControlCurrent(_stack, this, _section) && _shown != Read();

        internal void Refresh()
        {
            if (!NeedsRefresh) { return; }
            var state = Read();
            _shown = state;
            string settled = state.Visible switch
            {
                null => "Settled alignment unavailable.",
                0 => "No visible children.",
                int count when state.Overrides == 0 => FormattableString.Invariant($"No stack override on {count} visible children."),
                int count => FormattableString.Invariant($"Stack overrides {state.Overrides} of {count} visible children."),
            };
            Text = $"{state.Axis} cross axis. {settled}";
        }

        private CrossLayout Read()
        {
            bool horizontal = _stack.Orientation == Orientation.Vertical;
            var axis = horizontal ? Orientation.Horizontal : Orientation.Vertical;
            if (!_stack.IsVisibleInTree || _stack.IsLayoutDirty || _stack.Surface?.Host is not { Native: not null, IsRetiring: false })
            {
                return new(axis, Visible: null, Overrides: 0);
            }

            var flag = horizontal ? AlignmentArrangement.HorizontalOverride : AlignmentArrangement.VerticalOverride;
            int visible = 0;
            int overrides = 0;
            foreach (var child in _stack.Controls)
            {
                if (!child.IsVisibleInTree) { continue; }
                var arranged = child.SettledAlignment;
                if (child.IsLayoutDirty || arranged == AlignmentArrangement.None) { return new(axis, Visible: null, Overrides: 0); }
                visible++;
                if ((arranged & flag) != 0) { overrides++; }
            }
            return new(axis, visible, overrides);
        }

        private readonly record struct CrossLayout(Orientation Axis, int? Visible, int Overrides);
    }
}
