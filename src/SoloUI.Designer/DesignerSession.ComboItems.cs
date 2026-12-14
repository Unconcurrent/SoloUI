using System.Collections.ObjectModel;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _comboItemsMember =
        ComboBox.DesignInfo.Members.Single(member => member.Name == nameof(ComboBox.Items));
    private static readonly DesignMember _comboIndexMember =
        ComboBox.DesignInfo.Members.Single(member => member.Name == nameof(ComboBox.SelectedIndex));
    private static readonly DesignMember _comboTextMember =
        TextField.DesignInfo.Members.Single(member => member.Name == nameof(TextField.Text));
    private ComboItemsRow? _comboItemsRow;

    private static bool SameItemValues(object? left, object? right) => ReferenceEquals(left, right) ||
        left is IReadOnlyList<string> a && right is IReadOnlyList<string> b && a.SequenceEqual(b, StringComparer.Ordinal);

    private bool TryAddComboItemsRow(object owner, DesignMember member, StackPanel section)
    {
        if (!ReferenceEquals(member, _comboItemsMember) || !_catalog.UsesStockStringListEditor || owner is not ComboBox combo)
        {
            return false;
        }
        _comboItemsRow = new(this, combo, section);
        return true;
    }

    private void OnInspectorComboItemsChanged(ComboBox combo)
    {
        _comboItemsRow?.RefreshOwner(combo);
        _comboIndexRow?.RefreshOwner(combo);
    }

    private bool EditComboItems(ComboBox combo, Control editor, StackPanel section,
        Action<string> showError, object? proposed, int attachment)
    {
        if (!CanEdit(combo, editor, section, showError)) { return false; }
        if (combo.Attachment != attachment)
        {
            showError(_retiredObjectMessage);
            return false;
        }
        if (proposed is not IReadOnlyList<string> values)
        {
            showError("Provide a list of non-null text items.");
            return false;
        }
        try
        {
            var before = ReadComboItems(combo);
            // Seal the requested list and saved siblings before the control can publish selection or text callbacks.
            var sealedItems = Array.AsReadOnly(values.ToArray());
            if (sealedItems.Any(static item => item is null))
            {
                showError("Provide a list of non-null text items.");
                return false;
            }
            if (!CanEdit(combo, editor, section, showError)) { return false; }
            if (combo.Attachment != attachment || !SameComboItems(ReadComboItems(combo), before))
            {
                throw new StaleHistoryException("The ComboBox changed while reading the proposed items.");
            }
            var after = new ComboItemsState(sealedItems, ReconcileComboItems(combo, before.Saved, sealedItems));
            PublishComboItems(combo, attachment, before, after);
            if (!SameComboItems(before, after))
            {
                RecordEdit(session => session.ReplayComboItems(combo, attachment, after, before),
                    session => session.ReplayComboItems(combo, attachment, before, after));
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

    private void ReplayComboItems(ComboBox combo, int attachment, ComboItemsState expected, ComboItemsState desired)
    {
        VerifyHistoryOwner(combo, _comboItemsMember);
        if (combo.Attachment != attachment || !SameComboItems(ReadComboItems(combo), expected))
        {
            throw new StaleHistoryException("The ComboBox items or saved choice changed outside this edit.");
        }
        PublishComboItems(combo, attachment, expected, desired);
    }

    private void PublishComboItems(ComboBox combo, int attachment, ComboItemsState expected, ComboItemsState desired)
    {
        var published = SameItemValues(combo.Items, desired.Live) ? combo.Items : combo.AssignItems(desired.Live);
        VerifyHistoryOwner(combo, _comboItemsMember);
        if (combo.Attachment != attachment || !ReferenceEquals(published, combo.Items) ||
            !SameSavedComboItems(ReadSavedComboItems(combo), expected.Saved))
        {
            throw new StaleHistoryException("The ComboBox changed while applying its items.");
        }
        _document.Restore(combo, _comboItemsMember, desired.Saved.Items);
        _document.Restore(combo, _comboIndexMember, desired.Saved.Index);
        _document.Restore(combo, _comboTextMember, desired.Saved.Text);
        _comboIndexRow?.RefreshOwner(combo);
    }

    private ComboItemsState ReadComboItems(ComboBox combo) => new(combo.Items, ReadSavedComboItems(combo));

    private SavedComboItems ReadSavedComboItems(ComboBox combo) => new(_document.Declaration(combo, _comboItemsMember),
        _document.Declaration(combo, _comboIndexMember), _document.Declaration(combo, _comboTextMember));

    private static SavedComboItems ReconcileComboItems(ComboBox combo, SavedComboItems before, ReadOnlyCollection<string> items)
    {
        DesignDeclaration? nextItems = items.Count == 0 ? null : new(combo, _comboItemsMember, items);
        if (before.Index?.Value is not int index || before.Items?.Value is not IReadOnlyList<string> previous ||
            (uint)index >= (uint)previous.Count)
        {
            return new(nextItems, null, before.Text);
        }
        if (SameItemValues(previous, items)) { return before; }

        string choice = previous[index];
        int? match = ComboBox.FindItem(items, choice);
        DesignDeclaration? nextIndex = match is int found ? new(combo, _comboIndexMember, found) : null;
        var text = before.Text;
        if (text?.Value is string caption && caption == choice)
        {
            text = match is int kept ? new(combo, _comboTextMember, items[kept]) : null;
        }
        return new(nextItems, nextIndex, text);
    }

    private static bool SameComboItems(ComboItemsState left, ComboItemsState right) =>
        SameItemValues(left.Live, right.Live) && SameSavedComboItems(left.Saved, right.Saved);

    private static bool SameSavedComboItems(SavedComboItems left, SavedComboItems right) =>
        SameItemValues(left.Items?.Value, right.Items?.Value) && left.Index == right.Index && left.Text == right.Text;

    private readonly record struct ComboItemsState(IReadOnlyList<string> Live, SavedComboItems Saved);
    private readonly record struct SavedComboItems(DesignDeclaration? Items, DesignDeclaration? Index, DesignDeclaration? Text);
}
