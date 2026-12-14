using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly InputRule[] _inputRules =
    [
        new(InputMember(nameof(Control.Enabled)), "Enable", "Disable", ReadEnabled),
        new(InputMember(nameof(Control.Focusable)), "Allow focus", "Block focus", ReadFocusable),
        new(InputMember(nameof(Control.PointerFocusable)), "Allow default focus", "Skip default focus", ReadPointerFocusable),
        new(InputMember(nameof(Control.TabStop)), "Include", "Skip", ReadTabStop),
    ];
    private readonly List<InputEligibilityRow> _inputEligibilityRows = [];

    private static DesignMember InputMember(string name) =>
        Control.DesignInfo.Members.Single(member => member.Name == name);

    private bool TryAddInputEligibilityRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || owner is not Control control) { return false; }
        foreach (var rule in _inputRules)
        {
            if (!ReferenceEquals(rule.Member, member)) { continue; }
            _inputEligibilityRows.Add(new(this, control, rule, entry, section));
            return true;
        }
        return false;
    }

    private void OnInspectorInputEligibilityChanged(Control target)
    {
        foreach (var row in _inputEligibilityRows) { row.RefreshTarget(target); }
        _tabIndexRow?.RefreshTarget(target);
    }

    private static Feedback ReadEnabled(Control target, bool shown)
    {
        if (!target.Enabled) { return new("Input: disabled locally"); }
        if (!target.IsEnabledInTree) { return new("Input: disabled by ancestor"); }
        return new(shown && target.CanTakeInput ? "Input: eligible" : "Input: unavailable");
    }

    private static Feedback ReadFocusable(Control target, bool shown)
    {
        if (!shown || !target.CanHoldFocus) { return new("Direct focus: unavailable", "Tab: unavailable"); }
        return new(target.IsFocused ? "Direct focus: currently held" : "Direct focus: eligible", TabStatus(target));
    }

    private static Feedback ReadTabStop(Control target, bool shown) =>
        new(shown && target.CanHoldFocus ? TabStatus(target) : "Tab: unavailable");

    private static string TabStatus(Control control)
    {
        if (control.Parent is null) { return "Tab: outside the child order"; }
        return control.TabStop ? "Tab: eligible" : "Tab: skipped by TabStop";
    }

    private static Feedback ReadPointerFocusable(Control target, bool shown)
    {
        if (!shown || !target.CanHoldFocus) { return new("Default pointer focus: unavailable"); }
        if (target.IsInPointerCommandArea()) { return new("Default pointer focus: skipped in command area"); }
        if (target.TakesFocusOnlyBySelection) { return new("Default pointer focus: skipped for selectable display text"); }
        return new(target.PointerFocusable ? "Default pointer focus: eligible" : "Default pointer focus: skipped by request");
    }

    private sealed record InputRule(DesignMember Member, string Allow, string Block, Func<Control, bool, Feedback> Read);

    private readonly record struct Feedback(string Primary, string? Secondary = null);

    private sealed class InputEligibilityRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly InputRule _rule;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Popup? _surfacePopup;
        private readonly InspectorChoiceField _choice;
        private readonly MenuItem _allow;
        private readonly MenuItem _block;
        private readonly MenuItem _defaultChoice;
        private readonly Label _primary;
        private readonly Label _secondary;
        private State _shown;
        private int _revision;
        private OpenChoice? _opened;

        internal InputEligibilityRow(DesignerSession session, Control target, InputRule rule, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _rule = rule;
            _entry = entry;
            _section = section;
            _surfacePopup = target.Surface?.Root as Popup;
            string name = rule.Member.Name;
            _choice = new() { Name = "Property" + name, HorizontalAlignment = Alignment.Start, OpenChoices = Open };
            _allow = new(rule.Allow) { Name = name + "ChoiceTrue" };
            _block = new(rule.Block) { Name = name + "ChoiceFalse" };
            _allow.Click += (_, _) => Choose(true);
            _block.Click += (_, _) => Choose(false);
            _choice.Choices.Controls.Add(_allow);
            _choice.Choices.Controls.Add(_block);
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            _primary = new() { Name = "Effective" + name, Wrapping = TextWrapping.Wrap };
            _secondary = new() { Name = "Secondary" + name, Wrapping = TextWrapping.Wrap, Visible = false };
            Controls.Add(new Label { Text = name });
            Controls.Add(_choice);
            Controls.Add(new Label { Text = "After leaving F12" });
            Controls.Add(_primary);
            Controls.Add(_secondary);
            section.Controls.Add(this);
            Show(Read());
            if (_surfacePopup is not null)
            {
                _surfacePopup.Opened += OnShowingChanged;
                _surfacePopup.Closed += OnShowingChanged;
            }
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        internal bool NeedsRefresh => IsCurrent && _shown != Read();

        private State Read()
        {
            bool? declared = _entry.TryReadDeclared(_target, out var value) ? (bool)value! : null;
            bool shown = _target.Window == _session._original &&
                _target.Surface?.Host is { Native: not null, IsRetiring: false };
            return new(new(declared, _target.Attachment), (bool)_entry.Read(_target)!, _rule.Read(_target, shown));
        }

        internal void RefreshTarget(Control target)
        {
            if (ReferenceEquals(_target, target)) { Refresh(); }
        }

        private ValueTask OnShowingChanged(object? sender, EventArgs args)
        {
            Refresh();
            return default;
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (_shown != current) { Show(current); }
        }

        private void Show(State state)
        {
            if (_shown.Basis != state.Basis) { _revision++; }
            _shown = state;
            string value = state.Local ? _rule.Allow : _rule.Block;
            _choice.Text = state.Basis.Declared.HasValue ? value + " (Explicit)" : "Default (" + value + ")";
            _allow.Checked = state.Basis.Declared == true;
            _block.Checked = state.Basis.Declared == false;
            _defaultChoice.Checked = !state.Basis.Declared.HasValue;
            _primary.Text = state.Feedback.Primary;
            _secondary.Text = state.Feedback.Secondary ?? string.Empty;
            _secondary.Visible = state.Feedback.Secondary is not null;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, revision);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(bool? allowed)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError($"The live {_rule.Member.Name} declaration changed. Open the choices again.");
                return default;
            }
            return allowed is { } value ? Commit(() => _entry.SetValue(_target, value)) : Commit(() => _entry.Reset(_target));
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_target, _rule.Member, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _rule.Member);

        private void ShowError(string message) => _session._status.Text = message;

        protected override void Dispose(bool disposing)
        {
            if (disposing && _surfacePopup is not null)
            {
                _surfacePopup.Opened -= OnShowingChanged;
                _surfacePopup.Closed -= OnShowingChanged;
            }
            base.Dispose(disposing);
        }

        private readonly record struct Basis(bool? Declared, int Attachment);
        private readonly record struct State(Basis Basis, bool Local, Feedback Feedback);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
