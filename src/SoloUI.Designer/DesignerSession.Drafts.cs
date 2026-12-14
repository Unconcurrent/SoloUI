using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private readonly HashSet<DraftWatch> _pendingDrafts = [];

    private async ValueTask ApplyAsync(object instance, DesignMember member, IDesignValue value, PropertyEditor editor,
        StackPanel section, Func<bool> isCurrentRequest, Action? accepted = null, HostedTextLifetime? hosted = null,
        int? selectionModeAttachment = null, PanelThemeDraft? panelThemeDraft = null, MenuValueDraft? menuValue = null,
        RadioDraft? radioDraft = null, ProgressDraft? progressDraft = null, ScrollViewDraft? scrollViewDraft = null,
        CrossAlignmentDraft? crossAlignmentDraft = null)
    {
        var selectionMode = selectionModeAttachment.HasValue ? instance as ItemView : null;
        if (!CanApplyDraft(instance, member, editor, section, isCurrentRequest, hosted, selectionModeAttachment,
            panelThemeDraft, menuValue, radioDraft, progressDraft, scrollViewDraft, crossAlignmentDraft))
        {
            return;
        }
        int? selectionModeRevision = selectionMode?.SelectionModeRevision;
        editor.ErrorText = string.Empty;
        var before = Snapshot(instance, member, value);
        var combo = ReadsLiveComboValue(member) ? instance as ComboBox : null;
        int? comboAttachment = combo?.Attachment;
        var comboIndexBasis = combo is not null && ReferenceEquals(member, _comboIndexMember)
            ? ReadComboIndexBasis(combo) : (ComboIndexBasis?)null;
        using var draft = new DraftWatch(editor.Control, editor.DraftRevision);
        _pendingDrafts.Add(draft);
        Result<object?, Exception> result;
        bool pending;
        try
        {
            var commit = editor.CommitAsync();
            pending = !commit.IsCompleted;
            result = await commit;
        }
        finally
        {
            EndPendingInspectorDraft(draft);
        }
        if (!CanApplyDraft(instance, member, editor, section, isCurrentRequest, hosted, selectionModeAttachment,
            panelThemeDraft, menuValue, radioDraft, progressDraft, scrollViewDraft, crossAlignmentDraft))
        {
            return;
        }
        if (combo?.Attachment != comboAttachment)
        {
            editor.ErrorText = _retiredObjectMessage;
            return;
        }
        if (combo is not null && comboIndexBasis is { } basis && !SameComboIndexBasis(ReadComboIndexBasis(combo), basis))
        {
            editor.ErrorText = "The live or saved choice changed while Apply was pending. Apply again to continue.";
            return;
        }
        if (pending && !draft.IsCurrent)
        {
            editor.ErrorText = "The draft changed while Apply was pending. Apply the current draft to continue.";
            return;
        }
        if (selectionMode?.SelectionModeRevision != selectionModeRevision ||
            !SameValueSnapshot(Snapshot(instance, member, value), before))
        {
            editor.ErrorText = "The live property changed while Apply was pending. Apply again to continue.";
            return;
        }
        if (!result.IsSuccess)
        {
            editor.ErrorText = result.Error.Message;
            return;
        }
        if (CommitPropertyDraft(instance, member, value, editor, section, result.Value, reset: false,
            hosted, selectionModeAttachment, panelThemeDraft, menuValue, radioDraft, progressDraft, scrollViewDraft, crossAlignmentDraft))
        {
            panelThemeDraft?.Accept();
            menuValue?.Observe();
            editor.Accept(value, instance);
            accepted?.Invoke();
        }
    }

    private bool CanApplyDraft(object instance, DesignMember member, PropertyEditor editor, StackPanel section,
        Func<bool> isCurrentRequest, HostedTextLifetime? hosted, int? selectionModeAttachment,
        PanelThemeDraft? panelThemeDraft, MenuValueDraft? menuValue, RadioDraft? radioDraft, ProgressDraft? progressDraft,
        ScrollViewDraft? scrollViewDraft, CrossAlignmentDraft? crossAlignmentDraft)
    {
        void ShowError(string message) => editor.ErrorText = message;
        if (!isCurrentRequest() || !CanEdit(instance, editor.Control, section, ShowError, menuValue?.Member)) { return false; }
        if (menuValue is not null &&
            (!CheckMenuValue(menuValue, ShowError) || !AdmitMenuDraft(menuValue, ShowError))) { return false; }
        if (radioDraft is not null && !AdmitRadioDraft(radioDraft, ShowError)) { return false; }
        if (!CheckHostedTextLifetime(instance, member, hosted, ShowError)) { return false; }
        if (panelThemeDraft?.Refuse(editor) == true) { return false; }
        if (progressDraft?.Refuse(ShowError) == true) { return false; }
        if (scrollViewDraft is not null && !scrollViewDraft.Admit(ShowError)) { return false; }
        if (crossAlignmentDraft is not null && !crossAlignmentDraft.Admit(ShowError)) { return false; }
        return !selectionModeAttachment.HasValue ||
            CheckSelectionModeAttachment(instance as ItemView, selectionModeAttachment, ShowError);
    }

    private bool CommitPropertyDraft(object instance, DesignMember member, IDesignValue value, PropertyEditor editor,
        StackPanel section, object? proposed, bool reset, HostedTextLifetime? hosted, int? selectionModeAttachment,
        PanelThemeDraft? panelThemeDraft = null, MenuValueDraft? menuValue = null, RadioDraft? radioDraft = null,
        ProgressDraft? progressDraft = null, ScrollViewDraft? scrollViewDraft = null,
        CrossAlignmentDraft? crossAlignmentDraft = null)
    {
        if (crossAlignmentDraft is not null)
        {
            return crossAlignmentDraft.Commit(editor.Control, section, message => editor.ErrorText = message, (Alignment?)proposed, reset);
        }
        if (scrollViewDraft is not null)
        {
            return scrollViewDraft.Commit(editor.Control, section, message => editor.ErrorText = message, proposed, reset);
        }
        if (radioDraft is not null)
        {
            return EditRadio(radioDraft, editor.Control, section, message => editor.ErrorText = message,
                reset ? null : (bool?)proposed);
        }
        if (panelThemeDraft?.Refuse(editor, reset) == true) { return false; }
        if (menuValue is not null)
        {
            return EditMenuValue(menuValue, value, editor.Control, section, message => editor.ErrorText = message, proposed, reset);
        }
        if (progressDraft is not null)
        {
            return progressDraft.Commit(value, editor.Control, section, message => editor.ErrorText = message, proposed, reset);
        }
        if (selectionModeAttachment.HasValue && instance is ItemView view)
        {
            void ShowError(string message) => editor.ErrorText = message;
            if (!CheckSelectionModeAttachment(view, selectionModeAttachment, ShowError)) { return false; }
            return EditValue(view, member, value, editor.Control, section, ShowError,
                () => ChangeSelectionMode(view, value, reset ? null : (SelectionMode?)proposed));
        }
        if (instance is ComboBox combo && TryCommitComboDraft(combo, member, editor, section, proposed, reset) is bool committed)
        {
            return committed;
        }
        return EditValue(instance, member, value, editor.Control, section, message => editor.ErrorText = message, () =>
        {
            if (reset) { value.Reset(instance); }
            else { value.SetValue(instance, proposed); }
        }, hosted: hosted, ownerAttachment: panelThemeDraft?.Attachment);
    }

    private bool? TryCommitComboDraft(
        ComboBox combo, DesignMember member, PropertyEditor editor, StackPanel section, object? proposed, bool reset)
    {
        void ShowError(string message) => editor.ErrorText = message;
        if (ReferenceEquals(member, _comboItemsMember))
        {
            return EditComboItems(combo, editor.Control, section, ShowError, reset ? Array.Empty<string>() : proposed, combo.Attachment);
        }
        if (ReferenceEquals(member, _comboIndexMember))
        {
            return EditComboIndex(combo, editor.Control, section, ShowError, reset ? -1 : (int)proposed!, combo.Attachment);
        }
        if (ReferenceEquals(member, _comboEditableMember))
        {
            return EditComboEditable(combo, editor.Control, section, ShowError, reset ? null : (bool)proposed!, combo.Attachment);
        }
        return null;
    }

    private async ValueTask ApplyGuardedDraftAsync(PropertyEditor editor, Func<bool> canSubmit,
        Func<object?, bool> commit, Action accepted)
    {
        if (!canSubmit()) { return; }
        editor.ErrorText = string.Empty;
        using var draft = new DraftWatch(editor.Control, editor.DraftRevision);
        _pendingDrafts.Add(draft);
        Result<object?, Exception> result;
        bool pending;
        try
        {
            var operation = editor.CommitAsync();
            pending = !operation.IsCompleted;
            result = await operation;
        }
        finally { EndPendingInspectorDraft(draft); }

        if (!canSubmit()) { return; }
        if (pending && !draft.IsCurrent)
        {
            editor.ErrorText = "The draft changed while Apply was pending. Apply the current draft to continue.";
            return;
        }
        if (!result.IsSuccess) { editor.ErrorText = result.Error.Message; return; }
        if (commit(result.Value)) { accepted(); }
    }

    private void RetirePendingDrafts()
    {
        foreach (var draft in _pendingDrafts) { draft.Dispose(); }
        _pendingDrafts.Clear();
    }

    private void CancelPendingInspectorDraft(Control editor)
    {
        _pendingDrafts.RemoveWhere(draft =>
        {
            if (!ReferenceEquals(draft.Editor, editor)) { return false; }
            draft.Dispose();
            return true;
        });
        ClearPendingInspectorStatus();
    }

    private void EndPendingInspectorDraft(DraftWatch draft)
    {
        if (_pendingDrafts.Remove(draft)) { ClearPendingInspectorStatus(); }
    }

    private void ClearPendingInspectorStatus()
    {
        if (_pendingDrafts.Count == 0 && _status.Text == _awaitDraft) { _status.Text = string.Empty; }
    }

    private sealed class DraftWatch : IDisposable
    {
        private readonly Control _root;
        private readonly Func<long>? _readRevision;
        private readonly long _submittedRevision;
        private SurfaceRoot? _surface;
        private bool _retired;

        internal DraftWatch(Control root, Func<long>? readRevision)
        {
            _root = root;
            _readRevision = readRevision;
            if (readRevision is not null)
            {
                _submittedRevision = readRevision();
            }
            else if (root.Surface is { } surface)
            {
                _surface = surface;
                surface.ValueChanged += OnValueChange;
            }
            else
            {
                _retired = true;
            }
        }

        internal Control Editor => _root;
        internal bool IsCurrent => !_retired && (_readRevision is null || _readRevision() == _submittedRevision);

        private void OnValueChange(Control control)
        {
            for (var current = control; current is not null; current = current.Parent)
            {
                if (ReferenceEquals(current, _root))
                {
                    Dispose();
                    return;
                }
            }
        }

        public void Dispose()
        {
            _retired = true;
            if (_surface is not { } surface) { return; }
            _surface = null;
            surface.ValueChanged -= OnValueChange;
        }
    }
}
