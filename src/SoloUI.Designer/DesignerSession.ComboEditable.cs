using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ComboEditableState ReadComboEditable(ComboBox combo)
    {
        var entry = (IDesignValue)_comboEditableMember;
        return new(combo.Attachment, entry.TryReadDeclared(combo, out var value) ? (bool?)value : null,
            _document.Declaration(combo, _comboEditableMember), combo.Text);
    }

    private bool EditComboEditable(
        ComboBox combo, Control editor, StackPanel section, Action<string> showError, bool? value, int attachment)
    {
        if (!CanEdit(combo, editor, section, showError, _comboEditableMember)) { return false; }
        var before = ReadComboEditable(combo);
        if (before.Attachment != attachment)
        {
            showError(_retiredObjectMessage);
            return false;
        }
        try
        {
            string text = before.Value != value && value != true ? combo.SelectedItem ?? string.Empty : before.Text;
            var after = new ComboEditableState(attachment, value,
                value is bool declared ? new(combo, _comboEditableMember, declared) : null, text);
            PublishComboEditable(combo, before, after, restoreText: false);
            if (before != after)
            {
                RecordEdit(session => session.ReplayComboEditable(combo, after, before),
                    session => session.ReplayComboEditable(combo, before, after));
            }
            if (IsInspectorControlCurrent(combo, editor, section)) { showError(string.Empty); }
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            if (IsInspectorControlCurrent(combo, editor, section)) { showError(error.Message); }
            return false;
        }
    }

    private void ReplayComboEditable(ComboBox combo, ComboEditableState expected, ComboEditableState desired)
    {
        VerifyHistoryOwner(combo, _comboEditableMember);
        var current = ReadComboEditable(combo);
        bool restoresDraft = expected.Text != desired.Text;
        bool normalizesLiveText = current.Value != desired.Value && desired.Value != true &&
            current.Text != (combo.SelectedItem ?? string.Empty);
        if (current with { Text = expected.Text } != expected ||
            current.Text != expected.Text && (restoresDraft || normalizesLiveText))
        {
            throw new StaleHistoryException("The editable mode or its draft changed outside this edit.");
        }
        PublishComboEditable(combo, current, restoresDraft ? desired : desired with { Text = current.Text },
            restoreText: restoresDraft);
    }

    private void PublishComboEditable(ComboBox combo, ComboEditableState expected, ComboEditableState desired, bool restoreText)
    {
        var entry = (IDesignValue)_comboEditableMember;
        int index = combo.SelectedIndex;
        var items = combo.Items;
        if (desired.Value is bool mode) { entry.SetValue(combo, mode); }
        else { entry.Reset(combo); }

        VerifyHistoryOwner(combo, _comboEditableMember);
        string setterText = expected.Value != desired.Value && desired.Value != true ? combo.SelectedItem ?? string.Empty : expected.Text;
        var current = ReadComboEditable(combo);
        if (current != expected with { Value = desired.Value, Text = setterText } ||
            combo.SelectedIndex != index || !ReferenceEquals(items, combo.Items))
        {
            throw new StaleHistoryException("The ComboBox changed while applying its editable mode.");
        }
        if (restoreText && setterText != desired.Text)
        {
            combo.Text = desired.Text;
            VerifyHistoryOwner(combo, _comboEditableMember);
            if (ReadComboEditable(combo) != current with { Text = desired.Text } ||
                combo.SelectedIndex != index || !ReferenceEquals(items, combo.Items))
            {
                throw new StaleHistoryException("The ComboBox changed while restoring its editable draft.");
            }
        }
        _document.Restore(combo, _comboEditableMember, desired.Saved);
    }

    private readonly record struct ComboEditableState(int Attachment, bool? Value, DesignDeclaration? Saved, string Text);
}
