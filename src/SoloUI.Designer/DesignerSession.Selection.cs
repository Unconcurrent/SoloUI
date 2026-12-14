using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    // Only multi-selections need an array. The last entry owns the grips and the tree cursor.
    private Control[] _group = [];
    private List<EditOperation>? _compound;

    private bool SelectableMember(Control control) =>
        control != _original && _document.IsIncluded(control) && IsLiveAuthoringOwner(control);

    private Control[] SelectedControls() => _group.Length > 0 ? _group :
        Selection is { } current && SelectableMember(current) ? [current] : [];

    private void SelectControls(Control[] controls)
    {
        _quietHostedSelection = false;
        _group = controls.Length > 1 ? controls : [];
        Select(controls.Length == 0 ? _original : controls[^1]);
    }

    private static bool ContainsControl(Control parent, Control control)
    {
        for (Control? item = control; item is not null; item = item.Parent)
        {
            if (item == parent) { return true; }
        }
        return false;
    }

    private void ToggleMember(Control control)
    {
        if (!SelectableMember(control) || !TryFinishInspectorDrafts()) { return; }
        var controls = SelectedControls();
        if (controls.Contains(control)) { SelectControls(controls.Where(item => item != control).ToArray()); }
        else
        {
            // Moving the parent already moves its subtree.
            SelectControls([.. controls.Where(item => !ContainsControl(item, control) && !ContainsControl(control, item)), control]);
        }
    }

    private IEnumerable<Control> DesignChildren(Control parent) =>
        LiveChildren(parent, parent.Design).OfType<Control>().Where(SelectableMember);

    private void SelectSiblings()
    {
        if (!FinishBeforeDocumentCommand()) { return; }
        var current = Selection;
        var siblings = DesignChildren(current?.Parent ?? _original).ToList();
        if (current is not null && siblings.Remove(current)) { siblings.Add(current); }
        SelectControls([.. siblings]);
    }

    private bool SelectionCommand(KeyEventArgs key)
    {
        if (key.Modifiers == Shortcut.PrimaryModifier && key.Key == Key.A)
        {
            SelectSiblings();
            return true;
        }
        if (key.Modifiers == KeyModifiers.None && key.Key == Key.Escape)
        {
            if (_selectionDrag is not null) { EndSelectionDrag(); }
            else if (_revealPress is not null || _revealFocus is not null) { ClearRevealNavigation(); }
            else if (_placing is null && FinishBeforeDocumentCommand()) { SelectControls([]); }
            return true;
        }
        if (_revealFocus is not null || key.Modifiers is not (KeyModifiers.None or KeyModifiers.Shift)) { return false; }
        int step = key.Modifiers == KeyModifiers.Shift ? 10 : 1;
        var delta = key.Key switch
        {
            Key.Left => new SizeF(-step, 0),
            Key.Right => new SizeF(step, 0),
            Key.Up => new SizeF(0, -step),
            Key.Down => new SizeF(0, step),
            _ => SizeF.Empty,
        };
        if (delta.IsEmpty || !FinishBeforeDocumentCommand()) { return false; }
        var controls = SelectedControls();
        if (controls.Length == 0 || !controls.All(CanPosition)) { return false; }
        ApplyTogether(() =>
        {
            foreach (var control in controls) { SetGeometry(control, nameof(Control.Location), control.Location + delta); }
            SelectControls(controls);
        });
        return true;
    }

    private void SetGeometry(Control control, string name, object value)
    {
        var before = SnapshotProperty(control, name);
        before.Entry.SetValue(control, value);
        RecordValueEdit(before);
    }

    private readonly record struct SelectionState(object Primary, Control[] Group);
    private SelectionState CurrentSelection => new(_selected ?? _original, _group);

    private void RestoreSelection(SelectionState state)
    {
        _group = state.Group;
        Select(state.Primary);
    }

    private bool ApplyTogether(Action change)
    {
        if (_compound is not null) { throw new InvalidOperationException("A group edit is already in progress."); }
        var before = CurrentSelection;
        var edits = new List<EditOperation>();
        _compound = edits;
        try { change(); }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            ReplayTogether(edits, false, before);
            _status.Text = failure.Message;
            return false;
        }
        finally { _compound = null; }
        if (edits.Count == 0) { return true; }
        var after = CurrentSelection;
        RecordEdit(session => session.ReplayTogether(edits, false, before), session => session.ReplayTogether(edits, true, after));
        return true;
    }

    private void ReplayTogether(List<EditOperation> edits, bool forward, SelectionState target)
    {
        int count = 0;
        var original = CurrentSelection;
        try
        {
            for (; count < edits.Count; count++)
            {
                if (forward) { edits[count].Redo(this); }
                else { edits[^(count + 1)].Undo(this); }
            }
        }
        catch (Exception failure) when (failure is InvalidOperationException or ArgumentException)
        {
            while (count > 0)
            {
                if (forward) { edits[count - 1].Undo(this); }
                else { edits[^count].Redo(this); }
                count--;
            }
            RestoreSelection(original);
            throw;
        }
        RestoreSelection(target);
    }

    private ValueTask DeleteSelection()
    {
        if (_group.Length == 0) { return DeleteSingleSelection(); }
        var group = _group;
        if (!group.All(SelectableMember)) { return default; }
        ApplyTogether(() =>
        {
            for (int i = group.Length - 1; i >= 0; i--)
            {
                var child = group[i];
                if (FindOwner(child) is not { Member: IDesignItems, ChildOwner.Controls: not null } position ||
                    !IsLivePosition(position)) { throw new OwnedChildStructureChangedException(); }
                object[] removed = OwnedSubtree(child).ToArray();
                if (HasExternalReference(removed))
                {
                    throw new InvalidOperationException("Clear references to this selection before deleting it.");
                }
                position = TrackCollectionHistory(position, removed);
                Remove(position, removed, null);
                RecordEdit(session => session.ReplayReinsert(position, removed, null),
                    session => session.ReplayRemove(position, removed, null));
            }
        });
        return default;
    }
}
