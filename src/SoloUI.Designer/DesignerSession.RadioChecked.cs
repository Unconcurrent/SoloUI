using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private RadioCheckedRow? _radioCheckedRow;

    private bool TryAddRadioCheckedRow(object instance, DesignMember member, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || ReadRadioDraft(instance, member) is not { } draft) { return false; }
        _radioCheckedRow = new(this, draft, section);
        return true;
    }

    private void OnInspectorRadioCheckedChanged(RadioButton item)
    {
        if (_radioCheckedRow is { } row && ReferenceEquals(row.Item, item)) { row.Refresh(); }
    }

    private sealed class RadioCheckedRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly RadioDraft _draft;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyIsChecked", HorizontalAlignment = Alignment.Start };
        private readonly Label _state = new() { Name = "RadioCheckedState", Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Name = "RadioCheckedError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly MenuItem _unchecked;
        private readonly MenuItem _checked;
        private readonly MenuItem _defaultChoice;
        private OpenRadioChoice? _opened;

        internal RadioCheckedRow(DesignerSession session, RadioDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            _unchecked = AddChoice("Unchecked", false);
            _checked = AddChoice("Checked", true);
            _choice.OpenChoices = Open;
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            Controls.Add(new Label { Text = "IsChecked" });
            Controls.Add(_choice);
            Controls.Add(_state);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        internal RadioButton Item => _draft.Owner.Item;

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(Item, this, _section)) { return; }
            var current = _session.ReadRadioState(Item);
            _choice.Text = StateName(current.Live);
            _state.Text = "Saved: " + StateName(current.Saved);
            _checked.Checked = current.Live == true;
            _unchecked.Checked = current.Live == false;
            _defaultChoice.Checked = current.Live is null;
        }

        private static string StateName(bool? value) => value switch
        {
            true => "Checked",
            false => "Unchecked",
            null => "Unchecked (default)",
        };

        private MenuItem AddChoice(string text, bool value)
        {
            var item = new MenuItem(text) { Name = "RadioChoice" + text };
            item.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !_session.CanEdit(Item, this, _section, ShowError, _radioCheckedMember)) { return default; }
            if (!_session.IsRadioOwnerCurrent(_draft.Owner))
            {
                ShowError(_retiredObjectMessage);
                return default;
            }
            Refresh();
            var basis = _session.ReadRadioBasis(_draft.Owner);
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

        private ValueTask Choose(bool? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } pending ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, pending.Popup)) { return default; }
            if (!SameRadioBasis(pending.Basis, _session.ReadRadioBasis(_draft.Owner)))
            {
                ShowError("The live radio selection changed. Open the choices again.");
                return default;
            }
            return Commit(value);
        }

        private ValueTask Commit(bool? value)
        {
            if (value is null)
            {
                _opened = null;
                _choice.Choices.Close();
            }
            _ = _session.EditRadio(_draft, this, _section, ShowError, value);
            Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct OpenRadioChoice(Popup Popup, RadioBasis Basis);
    }
}
