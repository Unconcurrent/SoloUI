using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _finishDraft = "Finish this edit in the Inspector or press Escape there to discard it.";
    private const string _awaitDraft = "An Inspector edit is still pending.";
    private readonly List<InspectorExitDraft> _inspectorExitDrafts = [];

    private bool SelectFromUser(object target)
    {
        if (ReferenceEquals(target, _selected)) { return true; }
        if (!TryFinishInspectorDrafts()) { return false; }
        _quietHostedSelection = false;
        Select(target);
        return ReferenceEquals(target, _selected);
    }

    private bool TryFinishInspectorDrafts()
    {
        foreach (var pending in _pendingDrafts)
        {
            if (pending.Editor.Surface == _companion.OwnSurface) { return KeepDraft(pending.Editor, _awaitDraft); }
        }
        var previous = _selected;
        foreach (var draft in _inspectorExitDrafts)
        {
            if (draft.Editor.Surface != _companion.OwnSurface) { continue; }
            if (!draft.IsDirty()) { draft.NeedsConfirmation = false; continue; }
            if (draft.NeedsConfirmation) { return KeepDraft(draft.Editor, _finishDraft); }
            var completion = CompleteInspectorDraft(draft, explicitRequest: true);
            bool finished = completion.IsCompletedSuccessfully;
            _showing.Application.Boundary.Observe(completion);
            if (!finished)
            {
                draft.NeedsConfirmation = true;
                return KeepDraft(draft.Editor, _pendingDrafts.Count == 0 ? _finishDraft : _awaitDraft);
            }
            if (!ReferenceEquals(previous, _selected) || draft.Editor.IsDisposed) { return false; }
            if (draft.IsDirty())
            {
                draft.NeedsConfirmation = true;
                return KeepDraft(draft.Editor, _finishDraft);
            }
        }
        if (_status.Text is _finishDraft or _awaitDraft) { _status.Text = string.Empty; }
        return IsActive;
    }

    private bool KeepDraft(Control editor, string message)
    {
        _status.Text = message;
        if (editor.Surface == _companion.OwnSurface) { _propertyView.ScrollIntoView(editor); }
        return false;
    }

    private void TrackInspectorDraft(Control editor, Func<bool> isDirty, Func<ValueTask> complete, Action? retire = null,
        bool observesActions = false)
    {
        if (_inspectorExitDrafts.Count == 0)
        {
            _companion.OwnSurface.ValueChanged += OnInspectorDraftChanged;
            _companion.OwnSurface.ActionCompleted += OnInspectorActionCompleted;
        }
        _inspectorExitDrafts.Add(new(editor, isDirty, complete, retire, observesActions));
    }

    private void OnInspectorDraftChanged(Control changed)
    {
        // Read compound state after this input has finished changing its children, and
        // don't treat messages or effective-value readouts as edits to that state.
        if (!IsActive || changed is Label or ColorSwatch) { return; }
        QueueInspectorChange(changed, action: false);
    }

    private void OnInspectorActionCompleted(Control source)
    {
        if (IsActive) { QueueInspectorChange(source, action: true); }
    }

    private InspectorExitDraft? FindInspectorDraft(Control editor)
    {
        foreach (var draft in _inspectorExitDrafts)
        {
            if (ReferenceEquals(draft.Editor, editor)) { return draft; }
        }
        return null;
    }

    private void QueueInspectorChange(Control changed, bool action)
    {
        for (Control? child = changed; child is not null; child = child.Parent)
        {
            var draft = FindInspectorDraft(child);
            if (draft is null) { continue; }
            if (!action || draft.ObservesActions) { QueueInspectorDraft(draft); }
            return;
        }
    }

    private void QueueInspectorDraft(InspectorExitDraft draft)
    {
        if (draft.Queued) { return; }
        draft.Queued = true;
        _showing.Application.Dispatcher.Post(async () =>
        {
            draft.Queued = false;
            await CompleteInspectorDraft(draft, explicitRequest: false);
        });
    }

    private ValueTask SubmitInspectorDraft(Control editor, Func<ValueTask> complete) =>
        FindInspectorDraft(editor) is { } draft
            ? CompleteInspectorDraft(draft, explicitRequest: true) : complete();

    private async ValueTask CompleteInspectorDraft(InspectorExitDraft draft, bool explicitRequest)
    {
        if (!IsActive || draft.Editor.IsDisposed || draft.Editor.Surface != _companion.OwnSurface ||
            !_inspectorExitDrafts.Contains(draft) || (!explicitRequest && !draft.IsDirty())) { return; }
        if (draft.Applying)
        {
            if (!explicitRequest) { draft.ChangedWhileApplying = true; }
            return;
        }
        draft.Applying = true;
        int generation = draft.Generation;
        try
        {
            await draft.Complete();
            if (generation == draft.Generation && !draft.Editor.IsDisposed)
            {
                // A refused live edit must not become a fresh submission just
                // because the user tries to leave the row.
                draft.NeedsConfirmation = draft.IsDirty();
            }
        }
        finally
        {
            if (generation == draft.Generation)
            {
                draft.Applying = false;
                if (draft.ChangedWhileApplying)
                {
                    draft.ChangedWhileApplying = false;
                    QueueInspectorDraft(draft);
                }
            }
        }
    }

    private void TrackPropertyDraft(PropertyEditor editor, Func<ValueTask> complete)
    {
        var baseline = new DraftWatch(editor.Control, editor.DraftRevision);
        editor.DraftAccepted = () =>
        {
            baseline.Dispose();
            baseline = new(editor.Control, editor.DraftRevision);
        };
        TrackInspectorDraft(editor.Control, () => !baseline.IsCurrent, complete, () =>
        {
            editor.DraftAccepted = null;
            baseline.Dispose();
        }, observesActions: editor.DraftRevision is not null);
    }

    private void RetireInspectorExitDrafts()
    {
        _companion.OwnSurface.ValueChanged -= OnInspectorDraftChanged;
        _companion.OwnSurface.ActionCompleted -= OnInspectorActionCompleted;
        foreach (var draft in _inspectorExitDrafts) { draft.Retire?.Invoke(); }
        _inspectorExitDrafts.Clear();
    }

    private sealed record InspectorExitDraft(Control Editor, Func<bool> IsDirty, Func<ValueTask> Complete, Action? Retire,
        bool ObservesActions)
    {
        internal bool NeedsConfirmation { get; set; }
        internal bool Queued { get; set; }
        internal bool Applying { get; set; }
        internal bool ChangedWhileApplying { get; set; }
        internal int Generation { get; set; }
    }

    private static MenuItem AddDefaultChoice(InspectorChoiceField chooser, string title, Func<ValueTask> choose)
    {
        var item = new MenuItem(title);
        item.Click += (_, _) => choose();
        chooser.Choices.Controls.Add(item);
        return item;
    }

    private void BindInspectorCompletion(Control editor, Func<ValueTask> complete, Func<bool> accepts,
        Action? cancel = null, bool multiline = false, Func<bool>? dirty = null)
    {
        if (dirty is not null) { TrackInspectorDraft(editor, dirty, complete); }
        editor.KeyDown += (_, args) =>
        {
            if (args.Handled || args.IsRepeat || !accepts()) { return default; }
            if (args.Key == Key.Escape && cancel is not null)
            {
                args.Handled = true;
                CancelPendingInspectorDraft(editor);
                if (FindInspectorDraft(editor) is { } tracked)
                {
                    tracked.Generation++;
                    tracked.Applying = tracked.ChangedWhileApplying = false;
                }
                cancel();
                return default;
            }
            if (args.Key is not (Key.Enter or Key.NumpadEnter)) { return default; }
            if (multiline && (args.Modifiers & Shortcut.PrimaryModifier) == 0) { return default; }
            args.Handled = true;
            // Keep this input route free so Escape can retire a registered submission while it awaits its result.
            _showing.Application.Boundary.Observe(SubmitInspectorDraft(editor, complete));
            return default;
        };
        if (editor is ComboBox { Editable: false, ChoiceInvoked: null } combo)
        {
            combo.ChoiceInvoked = _ =>
            {
                if (accepts()) { CompleteChoice(); }
            };
        }
        if (editor is CheckBox box)
        {
            box.CheckedChanged += (_, _) =>
            {
                if (accepts()) { CompleteChoice(); }
                return default;
            };
        }

        void CompleteChoice()
        {
            var draft = FindInspectorDraft(editor);
            if (draft is not null) { QueueInspectorDraft(draft); }
            else { _showing.Application.Boundary.Observe(complete()); }
        }
    }

    private sealed class InspectorValueMode : StackPanel
    {
        private readonly ComboBox _choice;
        private bool _declared;

        internal InspectorValueMode(string member, string defaultLabel)
        {
            _choice = new ComboBox
            {
                Name = "PropertyMode" + member,
                ToolTipText = "Choose the value source",
                HorizontalAlignment = Alignment.Stretch,
                Items = ["Explicit value", defaultLabel],
            };
            Controls.Add(_choice);
            _choice.ChoiceInvoked = _ =>
            {
                if (_choice.Surface?.Host is { } host) { host.Application.Boundary.Observe(Choose()); }
            };
        }

        internal Func<bool, ValueTask>? Change { get; set; }

        internal void Observe(bool declared)
        {
            _declared = declared;
            _choice.SelectedIndex = declared ? 0 : 1;
        }

        private async ValueTask Choose()
        {
            if (_choice.SelectedIndex < 0 || Change is not { } change) { return; }
            await change(_choice.SelectedIndex == 1);
            if (!IsDisposed) { Observe(_declared); }
        }
    }
}
