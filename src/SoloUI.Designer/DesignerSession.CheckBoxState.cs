using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _isCheckedMember =
        CheckBox.DesignInfo.Members.Single(member => member.Name == nameof(CheckBox.IsChecked));
    private static readonly DesignMember _threeStateMember =
        CheckBox.DesignInfo.Members.Single(member => member.Name == nameof(CheckBox.ThreeState));
    private BooleanChoiceRow? _checkedStateRow;
    private BooleanChoiceRow? _threeStateRow;

    private bool TryAddCheckBoxStateRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not CheckBox box) { return false; }
        if (ReferenceEquals(member, _isCheckedMember) && _catalog.UsesStockNullableBooleanEditor)
        {
            _checkedStateRow = new(this, box, member, entry, section, "Unchecked", "Checked", "Mixed");
            return true;
        }
        if (ReferenceEquals(member, _threeStateMember) && _catalog.UsesStockBooleanEditor)
        {
            _threeStateRow = new(this, box, member, entry, section, "Off", "On");
            return true;
        }
        return false;
    }

    private void OnInspectorCheckBoxStateChanged(CheckBox box)
    {
        _checkedStateRow?.RefreshOwner(box);
        _threeStateRow?.RefreshOwner(box);
    }

    private sealed class BooleanChoiceRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _owner;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly string _off;
        private readonly string _on;
        private readonly string? _mixed;
        private readonly Panel? _panelThemeOwner;
        private readonly ProgressBar? _progressOwner;
        private readonly TabPage? _tabCloseOwner;
        private readonly TextArea? _textAreaOwner;
        private readonly bool _isToggleState;
        private readonly InspectorChoiceField _choice = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (bool? Value, MenuItem Command)[] _choices;
        private readonly MenuItem _defaultChoice;
        private State _shown;
        private int _revision;
        private OpenChoice? _opened;

        internal BooleanChoiceRow(DesignerSession session, Control owner, DesignMember member, IDesignValue entry,
            StackPanel section, string off, string on, string? mixed = null)
        {
            _session = session;
            _owner = owner;
            _member = member;
            _entry = entry;
            _section = section;
            _attachment = owner.Attachment;
            _off = off;
            _on = on;
            _mixed = mixed;
            _panelThemeOwner = ReferenceEquals(member, _panelThemeBackgroundMember) ? owner as Panel : null;
            _progressOwner = ReferenceEquals(member, _progressModeMember) ? owner as ProgressBar : null;
            _tabCloseOwner = ReferenceEquals(member, _tabCanCloseMember) ? owner as TabPage : null;
            _textAreaOwner = IsTextAreaBoolean(member) ? owner as TextArea : null;
            _isToggleState = IsToggleState(member);
            _choice.Name = "Property" + member.Name;
            _error.Name = member.Name + "ChoiceError";
            _choice.OpenChoices = Open;
            _choices = mixed is null ? [AddChoice(false), AddChoice(true)] : [AddChoice(false), AddChoice(true), AddChoice(null)];
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null, useDefault: true));
            Controls.Add(new Label { Text = member.Name });
            if (_panelThemeOwner is not null)
            {
                Controls.Add(new Label { Text = "Applies when BackColor is unset." });
            }
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Show(Read());
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);
        private State Read() => new(_entry.TryReadDeclared(_owner, out _), (bool?)_entry.Read(_owner),
            _panelThemeOwner is { } panel ? _session.ReadPanelThemeBasis(panel) : null,
            _progressOwner is { } progress ? _session.ReadProgressBasis(progress, _member) : null,
            _tabCloseOwner is { } tab ? _session.ReadTabCloseBasis(tab) : null,
            _textAreaOwner is { } area ? _session.ReadTextAreaValueBasis<bool>(area, _member) : null,
            _isToggleState ? _session.ReadToggleStateBasis(_owner, _member) : null);

        internal void RefreshOwner(Control owner)
        {
            if (ReferenceEquals(owner, _owner) && IsCurrent) { Refresh(); }
        }

        private void Refresh()
        {
            var live = Read();
            if (live != _shown) { Show(live); }
        }

        private void Show(State state)
        {
            _shown = state;
            _revision++;
            _choice.Text = state.PanelBasis is { } panel
                ? $"Live: {NameFor(state.Value)} · Saved: {(panel.Saved is null ? "Default" : "Theme background")}"
                : (state.Declared ? "Explicit: " : "Default: ") + NameFor(state.Value);
            if (state.ProgressBasis is { } progress)
            {
                _choice.Text = $"Live: {NameFor(state.Value)} · Saved: {NameFor(progress.Saved is not null)}";
            }
            if (state.TabCloseBasis is { } close && (close.Saved is not null) != state.Value.GetValueOrDefault())
            {
                _choice.Text = $"Live: {NameFor(state.Value)} · Saved: {NameFor(close.Saved is not null)}";
            }
            if (state.TextAreaBasis is { State: var area } && area.Live != area.Saved)
            {
                string saved = area.Saved is bool declared ? "Explicit: " + NameFor(declared) : "Default";
                _choice.Text += " · Saved: " + saved;
            }
            if (state.ToggleBasis is { State: var toggle } && toggle.Live != toggle.Saved)
            {
                string saved = toggle.Saved is bool declared ? "Explicit: " + NameFor(declared) : "Default";
                _choice.Text += " · Saved: " + saved;
            }
            foreach (var (value, item) in _choices) { item.Checked = state.Declared && value == state.Value; }
            _defaultChoice.Checked = !state.Declared;
        }

        private string NameFor(bool? value) => value switch
        {
            true => _on,
            false => _off,
            null => _mixed ?? _off,
        };

        private (bool? Value, MenuItem Command) AddChoice(bool? value)
        {
            var item = new MenuItem(NameFor(value));
            item.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(item);
            return (value, item);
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

        private ValueTask Choose(bool? value, bool useDefault = false)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live value changed. Open the choices again.");
                return default;
            }
            return Commit(value, reset: useDefault);
        }

        private ValueTask Commit(bool? value, bool reset)
        {
            if (_owner is ComboBox combo)
            {
                _ = _session.EditComboEditable(combo, this, _section, ShowError, value, _attachment);
            }
            else if (_progressOwner is { } progress)
            {
                _ = _session.EditProgress(progress, _member, _entry, this, _section, ShowError, value, reset, _attachment);
            }
            else if (_tabCloseOwner is { } tab)
            {
                _ = _session.EditTabClose(tab, _entry, this, _section, ShowError, reset ? null : value, _attachment);
            }
            else if (_textAreaOwner is { } area)
            {
                _ = _session.EditTextAreaValue(area, _member, _attachment, reset ? null : value, () => IsCurrent, ShowError);
            }
            else if (_isToggleState)
            {
                _ = _session.EditToggleState(_owner, _member, _attachment, reset ? null : value, () => IsCurrent, ShowError);
            }
            else
            {
                _ = _session.EditValue(_owner, _member, _entry, this, _section, ShowError, () =>
                {
                    if (reset) { _entry.Reset(_owner); }
                    else { _entry.SetValue(_owner, value); }
                }, ownerAttachment: _panelThemeOwner is null ? null : _attachment);
            }
            if (IsCurrent) { Refresh(); }
            return default;
        }

        private bool CanEdit()
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError)) { return false; }
            if (_owner.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct State(bool Declared, bool? Value, PanelThemeBasis? PanelBasis,
            ProgressBasis? ProgressBasis, TabCloseBasis? TabCloseBasis, TextAreaValueBasis<bool>? TextAreaBasis,
            ToggleStateBasis? ToggleBasis);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
