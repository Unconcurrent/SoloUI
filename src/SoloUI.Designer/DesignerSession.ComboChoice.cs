using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _comboEditableMember =
        ComboBox.DesignInfo.Members.Single(member => member.Name == nameof(ComboBox.Editable));
    private BooleanChoiceRow? _comboEditableRow;
    private ComboIndexRow? _comboIndexRow;

    private bool TryAddComboChoiceRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not ComboBox combo) { return false; }
        if (ReferenceEquals(member, _comboEditableMember) && _catalog.UsesStockBooleanEditor)
        {
            _comboEditableRow = new(this, combo, member, entry, section, "Off", "On");
            return true;
        }
        if (ReferenceEquals(member, _comboIndexMember) && _catalog.UsesStockIntegerEditor)
        {
            _comboIndexRow = new(this, combo, section);
            return true;
        }
        return false;
    }

    private static bool ReadsLiveComboValue(DesignMember member) => ReferenceEquals(member, _comboItemsMember) ||
        ReferenceEquals(member, _comboIndexMember) || ReferenceEquals(member, _comboEditableMember);

    private void OnInspectorComboChoiceChanged(ComboBox combo)
    {
        _comboEditableRow?.RefreshOwner(combo);
        _comboIndexRow?.RefreshOwner(combo);
    }

    private ComboIndexBasis ReadComboIndexBasis(ComboBox combo) =>
        new(combo.Attachment, combo.Items, combo.SelectedIndex, ReadSavedComboItems(combo));

    private static bool SameComboIndexBasis(ComboIndexBasis left, ComboIndexBasis right) =>
        left.Attachment == right.Attachment && left.Index == right.Index &&
        SameItemValues(left.Items, right.Items) && SameSavedComboItems(left.Saved, right.Saved);

    private static string? ComboIndexProblem(ComboIndexBasis basis, int index)
    {
        if (index == -1) { return null; }
        if ((uint)index >= (uint)basis.Items.Count) { return "Choose -1 or an index from the live items."; }
        if (basis.Saved.Items?.Value is not IReadOnlyList<string> saved || (uint)index >= (uint)saved.Count)
        {
            return "This position is missing from saved Items. Author Items first.";
        }
        return string.Equals(basis.Items[index], saved[index], StringComparison.Ordinal) ? null :
            "Live and saved Items differ at this position. Author Items first.";
    }

    private bool EditComboIndex(ComboBox combo, Control editor, StackPanel section, Action<string> showError, int index, int attachment)
    {
        if (!CanEdit(combo, editor, section, showError, _comboIndexMember)) { return false; }
        var basis = ReadComboIndexBasis(combo);
        if (basis.Attachment != attachment)
        {
            showError(_retiredObjectMessage);
            return false;
        }
        if (ComboIndexProblem(basis, index) is { } problem)
        {
            showError(problem);
            return false;
        }
        try
        {
            var before = new ComboIndexState(basis, combo.Text);
            var after = new ComboIndexState(basis with { Index = index, Saved = SaveComboIndex(combo, basis.Saved, index) },
                index < 0 ? string.Empty : basis.Items[index]);
            PublishComboIndex(combo, before, after, replay: false);
            if (!SameComboIndexState(before, after))
            {
                RecordEdit(session => session.ReplayComboIndex(combo, after, before),
                    session => session.ReplayComboIndex(combo, before, after));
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

    private static SavedComboItems SaveComboIndex(ComboBox combo, SavedComboItems before, int index)
    {
        var next = index < 0 ? null : new DesignDeclaration(combo, _comboIndexMember, index);
        var caption = before.Text;
        var items = before.Items?.Value as IReadOnlyList<string>;
        if (caption?.Value is string text && IsDerivedComboCaption(text, before.Index, items))
        {
            caption = index < 0 ? null : new(combo, _comboTextMember, items![index]);
        }
        return before with { Index = next, Text = caption };
    }

    private static bool IsDerivedComboCaption(string text, DesignDeclaration? selected, IReadOnlyList<string>? items) =>
        selected is null ? text.Length == 0 :
        selected.Value is int index && items is not null && (uint)index < (uint)items.Count && text == items[index];

    private static bool SameComboIndexState(ComboIndexState left, ComboIndexState right) =>
        SameComboIndexBasis(left.Basis, right.Basis) && left.Text == right.Text;

    private void ReplayComboIndex(ComboBox combo, ComboIndexState expected, ComboIndexState desired)
    {
        VerifyHistoryOwner(combo, _comboIndexMember);
        if (!SameComboIndexState(new(ReadComboIndexBasis(combo), combo.Text), expected) ||
            !HasValidSavedIndex(desired.Basis.Saved))
        {
            throw new StaleHistoryException("The committed choice, text or Items changed outside this edit.");
        }
        PublishComboIndex(combo, expected, desired, replay: true);
    }

    private static bool HasValidSavedIndex(SavedComboItems saved) => saved.Index is null ||
        saved.Index.Value is int index && saved.Items?.Value is IReadOnlyList<string> items && (uint)index < (uint)items.Count;

    private void PublishComboIndex(ComboBox combo, ComboIndexState expected, ComboIndexState desired, bool replay)
    {
        var liveItems = combo.Items;
        int index = desired.Basis.Index;
        if (replay) { combo.RestoreDesignSelection(index, desired.Text); }
        else { combo.SelectedIndex = index; }

        VerifyHistoryOwner(combo, _comboIndexMember);
        if (combo.Attachment != expected.Basis.Attachment || !ReferenceEquals(combo.Items, liveItems) ||
            combo.SelectedIndex != index || combo.Text != desired.Text ||
            !SameSavedComboItems(ReadSavedComboItems(combo), expected.Basis.Saved))
        {
            throw new StaleHistoryException("The ComboBox changed while applying its choice.");
        }
        _document.Restore(combo, _comboIndexMember, desired.Basis.Saved.Index);
        _document.Restore(combo, _comboTextMember, desired.Basis.Saved.Text);
        _comboIndexRow?.RefreshOwner(combo);
    }

    private readonly record struct ComboIndexBasis(int Attachment, IReadOnlyList<string> Items, int Index, SavedComboItems Saved);
    private readonly record struct ComboIndexState(ComboIndexBasis Basis, string Text);
}
