using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _radioCheckedMember =
        RadioButton.DesignInfo.Members.Single(static member => member.Name == nameof(RadioButton.IsChecked));
    private static IDesignValue RadioChecked => (IDesignValue)_radioCheckedMember;

    private RadioDraft? ReadRadioDraft(object instance, DesignMember member)
    {
        if (!ReferenceEquals(member, _radioCheckedMember) || instance is not RadioButton item) { return null; }
        var edge = FindOwner(item);
        var owner = new RadioOwner(item, ReadRadioPlacement(item), edge?.Owner, edge?.Member);
        return new(owner, ReadRadioBasis(owner));
    }

    private bool IsRadioOwnerCurrent(RadioOwner owner) =>
        IsActive && SameRadioPlacement(owner.Item, owner.Placement) && IsLiveAuthoringOwner(owner.Item) &&
        FindOwner(owner.Item) is { } edge && ReferenceEquals(edge.Owner, owner.AuthoredParent) &&
        ReferenceEquals(edge.Member, owner.AuthoredMember);

    private static RadioPlacement ReadRadioPlacement(RadioButton item) => new(item.Parent, item.ParentRevision, item.Attachment);

    private static bool SameRadioPlacement(RadioButton item, RadioPlacement placement) =>
        !item.IsDisposingOrDisposed && ReferenceEquals(item.Parent, placement.Parent) &&
        item.ParentRevision == placement.ParentRevision && item.Attachment == placement.Attachment;

    private static bool? ReadRadioDeclaration(RadioButton item) =>
        RadioChecked.TryReadDeclared(item, out var value) ? (bool?)value : null;

    private RadioState ReadRadioState(RadioButton item) =>
        new(item, ReadRadioPlacement(item), ReadRadioDeclaration(item), (bool?)_document.Declaration(item, _radioCheckedMember)?.Value);

    private bool AdmitRadioDraft(RadioDraft draft, Action<string> showError)
    {
        if (!IsRadioOwnerCurrent(draft.Owner))
        {
            showError(_retiredObjectMessage);
            return false;
        }
        var current = ReadRadioBasis(draft.Owner);
        if (SameRadioBasis(draft.Observed, current)) { return true; }
        draft.Observed = current;
        showError("The live radio selection changed. Apply again to continue.");
        return false;
    }

    private bool EditRadio(RadioDraft draft, Control editor, StackPanel section, Action<string> showError, bool? requested)
    {
        var owner = draft.Owner;
        if (!CanEdit(owner.Item, editor, section, showError, _radioCheckedMember)) { return false; }
        try
        {
            if (!IsRadioOwnerCurrent(owner)) { throw new StaleHistoryException(_retiredObjectMessage); }
            var edit = PlanRadioEdit(owner, requested);
            WriteRadioSelection(edit, edit.Before, edit.After, primary: 0,
                () => IsInspectorControlCurrent(owner.Item, editor, section));
            draft.Observed = ReadRadioBasis(owner);
            if (!edit.Before.SequenceEqual(edit.After))
            {
                RecordEdit(session => session.ReplayRadioEdit(edit, forward: false),
                    session => session.ReplayRadioEdit(edit, forward: true));
            }
            showError(string.Empty);
            return true;
        }
        catch (InvalidOperationException failure)
        {
            if (IsInspectorControlCurrent(owner.Item, editor, section)) { showError(failure.Message); }
            return false;
        }
    }

    private RadioEdit PlanRadioEdit(RadioOwner owner, bool? requested)
    {
        var before = new List<RadioState> { ReadRadioState(owner.Item) };
        var after = new List<RadioState> { before[0] with { Live = requested, Saved = requested } };
        if (owner.Placement.Parent is { } parent)
        {
            foreach (var control in parent.Children)
            {
                if (control is RadioButton { IsChecked: true } item && !ReferenceEquals(item, owner.Item))
                {
                    var state = ReadRadioState(item);
                    before.Add(state);
                    after.Add(requested == true ? state with { Live = false } : state);
                }
            }
        }
        if (requested == true)
        {
            AddSavedRadioPeers(owner, before, after);
        }
        return new(owner, before.ToArray(), after.ToArray());
    }

    private void AddSavedRadioPeers(RadioOwner owner, List<RadioState> before, List<RadioState> after)
    {
        foreach (var item in SavedRadioPeers(owner))
        {
            if (!ReferenceEquals(item.Parent, owner.Placement.Parent) || !IsLiveAuthoringOwner(item))
            {
                throw new InvalidOperationException("An authored checked radio has moved out of this group.");
            }

            int index = before.FindIndex(state => ReferenceEquals(state.Item, item));
            if (index < 0)
            {
                var state = ReadRadioState(item);
                before.Add(state);
                after.Add(state with { Saved = false });
            }
            else
            {
                after[index] = after[index] with { Saved = false };
            }
        }
    }

    private IEnumerable<RadioButton> SavedRadioPeers(RadioOwner owner)
    {
        foreach (var relation in _document.Content)
        {
            if (!ReferenceEquals(relation.Instance, owner.AuthoredParent)) { continue; }
            if (relation.Member is IDesignItems && relation.Value is IEnumerable<object> children)
            {
                foreach (var child in children)
                {
                    if (IsSavedRadioPeer(child, owner.Item)) { yield return (RadioButton)child; }
                }
            }
            else if (relation.Member is IDesignContent { Kind: DesignContentKind.Slot } && IsSavedRadioPeer(relation.Value, owner.Item))
            {
                yield return (RadioButton)relation.Value!;
            }
        }
    }

    private bool IsSavedRadioPeer(object? value, RadioButton target) =>
        value is RadioButton peer && !ReferenceEquals(peer, target) && _document.IsIncluded(peer) &&
        _document.Declaration(peer, _radioCheckedMember)?.Value is true;

    private void ReplayRadioEdit(RadioEdit edit, bool forward)
    {
        var current = forward ? edit.Before : edit.After;
        var next = forward ? edit.After : edit.Before;
        int currentWinner = Array.FindIndex(current, state => state.Live == true);
        int nextWinner = Array.FindIndex(next, state => state.Live == true);
        int primary = currentWinner == nextWinner ? -1 : nextWinner >= 0 ? nextWinner : currentWinner;
        WriteRadioSelection(edit, current, next, primary);
    }

    private void WriteRadioSelection(RadioEdit edit, RadioState[] current, RadioState[] next, int primary,
        Func<bool>? canPublish = null)
    {
        VerifyRadioStates(edit.Owner, current);
        if (primary >= 0)
        {
            ApplyRadioPrimary(edit.Owner, current, next, primary);
        }
        foreach (var state in next)
        {
            var live = ReadRadioDeclaration(state.Item);
            if (live == state.Live) { continue; }
            // The primary setter already settled the effective group before publishing its events.
            if ((live == true) != (state.Live == true)) { throw new StaleHistoryException(_radioStateChanged); }
            ApplyRadioDeclaration(state.Item, state.Live);
        }

        VerifyRadioStates(edit.Owner, next, current);
        if (canPublish?.Invoke() == false) { throw new StaleHistoryException(_retiredObjectMessage); }
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i].Saved == next[i].Saved) { continue; }
            var item = next[i].Item;
            var saved = next[i].Saved is bool value ? new DesignDeclaration(item, _radioCheckedMember, value) : null;
            _document.Restore(item, _radioCheckedMember, saved);
        }
    }

    private void ApplyRadioPrimary(RadioOwner owner, RadioState[] current, RadioState[] next, int primary)
    {
        var revisions = new int[current.Length];
        var interim = new RadioState[current.Length];
        bool? requested = next[primary].Live;
        for (int i = 0; i < current.Length; i++)
        {
            var state = current[i];
            bool? live = i == primary ? requested : requested == true && state.Live == true ? false : state.Live;
            interim[i] = state with { Live = live };
            revisions[i] = state.Item.CheckedRevision + (state.Live == live ? 0 : 1);
        }

        ApplyRadioDeclaration(current[primary].Item, requested);
        VerifyRadioStates(owner, interim);
        for (int i = 0; i < revisions.Length; i++)
        {
            if (current[i].Item.CheckedRevision != revisions[i]) { throw new StaleHistoryException(_radioStateChanged); }
        }
    }

    private void VerifyRadioStates(RadioOwner owner, RadioState[] states, RadioState[]? savedBasis = null)
    {
        if (!IsRadioOwnerCurrent(owner)) { throw new StaleHistoryException(_retiredObjectMessage); }
        for (int i = 0; i < states.Length; i++)
        {
            var state = states[i];
            if (!SameRadioPlacement(state.Item, state.Placement)) { throw new StaleHistoryException(_retiredObjectMessage); }
            if (ReadRadioDeclaration(state.Item) != state.Live ||
                (bool?)_document.Declaration(state.Item, _radioCheckedMember)?.Value != (savedBasis ?? states)[i].Saved)
            {
                throw new StaleHistoryException(_radioStateChanged);
            }
        }

        if (owner.Placement.Parent is not { } parent) { return; }
        foreach (var child in parent.Children)
        {
            if (child is RadioButton { IsChecked: true } radio && !states.Any(state => ReferenceEquals(state.Item, radio)))
            {
                throw new StaleHistoryException(_radioStateChanged);
            }
        }
    }

    private static void ApplyRadioDeclaration(RadioButton item, bool? value)
    {
        if (value is bool declared) { item.IsChecked = declared; }
        else { RadioChecked.Reset(item); }
    }

    private RadioBasis ReadRadioBasis(RadioOwner owner)
    {
        var participants = new List<RadioAdmission> { ReadRadioAdmission(owner.Item) };
        if (owner.Placement.Parent is { } parent)
        {
            foreach (var child in parent.Children)
            {
                if (child is RadioButton { IsChecked: true } peer && !ReferenceEquals(peer, owner.Item))
                {
                    participants.Add(ReadRadioAdmission(peer));
                }
            }
        }
        foreach (var peer in SavedRadioPeers(owner))
        {
            if (!participants.Exists(value => ReferenceEquals(value.State.Item, peer)))
            {
                participants.Add(ReadRadioAdmission(peer));
            }
        }
        return new(participants.ToArray());
    }

    private RadioAdmission ReadRadioAdmission(RadioButton item) => new(ReadRadioState(item), item.CheckedRevision);

    private static bool SameRadioBasis(RadioBasis expected, RadioBasis current)
    {
        if (expected.Participants.Length != current.Participants.Length) { return false; }
        for (int i = 0; i < expected.Participants.Length; i++)
        {
            var before = expected.Participants[i];
            var now = current.Participants[i];
            if (!ReferenceEquals(before.State.Item, now.State.Item) ||
                !ReferenceEquals(before.State.Placement.Parent, now.State.Placement.Parent) ||
                before.State.Placement.ParentRevision != now.State.Placement.ParentRevision ||
                before.State.Placement.Attachment != now.State.Placement.Attachment ||
                before.State.Live != now.State.Live || before.State.Saved != now.State.Saved ||
                before.Revision != now.Revision) { return false; }
        }
        return true;
    }

    private const string _radioStateChanged = "The application changed the radio selection during the edit.";
    private readonly record struct RadioPlacement(Control? Parent, int ParentRevision, int Attachment);
    private sealed record RadioOwner(RadioButton Item, RadioPlacement Placement, object? AuthoredParent, DesignMember? AuthoredMember);
    private readonly record struct RadioState(RadioButton Item, RadioPlacement Placement, bool? Live, bool? Saved);
    private readonly record struct RadioAdmission(RadioState State, int Revision);
    private readonly record struct RadioBasis(RadioAdmission[] Participants);
    private sealed record RadioEdit(RadioOwner Owner, RadioState[] Before, RadioState[] After);

    private sealed class RadioDraft(RadioOwner owner, RadioBasis observed)
    {
        internal RadioOwner Owner { get; } = owner;
        internal RadioBasis Observed { get; set; } = observed;
    }
}
