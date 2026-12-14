using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private void AddProperty(DesignObject item, DesignMember member, IDesignValue value, StackPanel section)
    {
        if (item.Instance is Control owner && member.EditRevision is { } revision)
        {
            AddRevisionedProperty(owner, member, value, section, revision);
            return;
        }

        var hosted = ReadHostedTextLifetime(item.Instance, member);
        var menuValue = ReadMenuValueDraft(item.Instance, member);
        var radioDraft = ReadRadioDraft(item.Instance, member);
        var scrollViewDraft = ReadScrollViewDraft(item.Instance, member, value);
        var crossAlignmentDraft = ReadCrossAlignmentDraft(item.Instance, member, value);
        var progressDraft = BeginProgressDraft(item.Instance, member);
        int? selectionModeAttachment = ReferenceEquals(member, _selectionModeMember)
            ? (item.Instance as ItemView)?.Attachment : null;
        var panelThemeDraft = BeginPanelThemeDraft(item.Instance, member);
        var initial = ReadInitialPropertyValue(item, member, value, hosted, menuValue, radioDraft, scrollViewDraft,
            crossAlignmentDraft);
        PropertyEditor? editor;
        try
        {
            bool multiline = IsDocumentText(member) && item.Instance is TextField { Editing.Multiline: true };
            editor = CreatePropertyEditor(member, value, initial, multiline);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
            return;
        }
        if (editor is null)
        {
            section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
            return;
        }

        editor.Control.Name = "Property" + member.Name;
        if (IsNameMember(member) && editor.Control is TextBox name) { name.Placeholder = "Unnamed (optional)"; }
        bool live = editor.LiveText && IsLiveTextMember(item.Instance, member);
        bool refreshing = false;
        string? liveAccepted = (editor.Control as TextField)?.Text;
        int request = 0;
        string defaultLabel = member.Name == nameof(Control.Font) && value.ValueType == typeof(Text.Font) ? "Inherit font" : "Default";
        var mode = new InspectorValueMode(member.Name, defaultLabel);
        mode.Change = ChangeMode;
        ObserveMode();
        AddInspectorPropertyRow(section, member.Name, editor.Control, mode);
        AddMenuShortcutPreview(member, editor.Control, section);
        if (live && editor.Control is TextField field)
        {
            TrackInspectorDraft(field, () => !refreshing && field.Text != liveAccepted, () =>
            {
                CommitLive(field);
                return default;
            });
            field.KeyDown += (_, args) => HandleLiveTextHistory(args);
        }
        else
        {
            TrackPropertyDraft(editor, CommitDraft);
            BindInspectorCompletion(editor.Control, CommitDraft,
                () => !refreshing && IsInspectorControlCurrent(item.Instance, editor.Control, section), () =>
                {
                    request++;
                    editor.ResetDraft(value.Read(item.Instance));
                    editor.ErrorText = string.Empty;
                    ObserveMode();
                });
        }

        void ObserveMode() => mode.Observe(value.TryReadDeclared(item.Instance, out _));

        void CommitLive(TextField field)
        {
            if (EditValue(item.Instance, member, value, editor, section,
                () =>
                {
                    if (menuValue is { } menu) { ChangeMenuValue(menu, value, field.Text, reset: false); }
                    else { value.SetValue(item.Instance, field.Text); }
                }, editor.Control))
            {
                liveAccepted = field.Text;
                ObserveMode();
            }
        }

        ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault)
            {
                if (live && editor.Control is TextField field)
                {
                    CommitLive(field);
                    return default;
                }
                return SubmitInspectorDraft(editor.Control, CommitDraft);
            }

            _textEdit = null;
            request++;
            if (CommitPropertyDraft(item.Instance, member, value, editor, section, proposed: null, reset: true,
                hosted, selectionModeAttachment, panelThemeDraft, menuValue, radioDraft, progressDraft, scrollViewDraft,
                crossAlignmentDraft))
            {
                refreshing = true;
                try
                {
                    editor.ResetDraft(value.Read(item.Instance));
                    liveAccepted = (editor.Control as TextField)?.Text;
                }
                finally { refreshing = false; }
                ObserveMode();
            }
            return default;
        }

        ValueTask CommitDraft()
        {
            int submitted = ++request;
            if (RefuseMalformedDateCulture(item.Instance, member, editor, section)) { return default; }
            return ApplyAsync(item.Instance, member, value, editor, section, () => request == submitted,
                accepted: ObserveMode, hosted: hosted, selectionModeAttachment: selectionModeAttachment,
                panelThemeDraft: panelThemeDraft, radioDraft: radioDraft, menuValue: menuValue, progressDraft: progressDraft,
                scrollViewDraft: scrollViewDraft, crossAlignmentDraft: crossAlignmentDraft);
        }
    }
}
