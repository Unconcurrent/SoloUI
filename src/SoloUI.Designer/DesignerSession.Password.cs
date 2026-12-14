using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _passwordMember =
        TextBox.DesignInfo.Members.Single(static member => member.Name == nameof(TextBox.Password));
    private PasswordReadout? _passwordReadout;

    private bool TryAddPasswordRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not TextBox field || !ReferenceEquals(member, _passwordMember)) { return false; }
        var draft = new PasswordDraft(this, field, entry);
        var readout = new PasswordReadout(this, draft, section);
        _passwordReadout = readout;
        if (_catalog.UsesStockBooleanEditor) { section.Controls.Add(new PasswordChoice(draft, section, readout)); }
        else { AddRegisteredPasswordRow(draft, section, readout); }
        readout.Refresh();
        return true;
    }

    private void OnInspectorPasswordDeclarationChanged(TextBox field)
    {
        if (ReferenceEquals(_selected, field)) { _passwordReadout?.Refresh(); }
    }

    private void AddRegisteredPasswordRow(PasswordDraft draft, StackPanel section, PasswordReadout readout)
    {
        section.Controls.Add(new Label { Text = nameof(TextBox.Password) });
        section.Controls.Add(readout);
        PropertyEditor? editor;
        try
        {
            editor = CreatePropertyEditor(_passwordMember, draft.Entry, draft.Field.PasswordDeclaration.GetValueOrDefault(),
                multiline: false);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = failure.Message });
            return;
        }
        if (editor is null) { return; }

        editor.Control.Name = "PropertyPassword";
        section.Controls.Add(editor.Control);
        var mode = new InspectorValueMode("Password", "Default");
        section.Controls.Add(mode);
        readout.UpdateChoice = declared => mode.Observe(declared.HasValue);
        int request = 0;
        mode.Change = useDefault =>
        {
            if (!useDefault) { return Apply(); }
            request++;
            if (draft.Commit(editor.Control, section, ShowError, null)) { Accept(); }
            return default;
        };
        BindInspectorCompletion(editor.Control, Apply, () => IsInspectorControlCurrent(draft.Field, editor.Control, section),
            () => { request++; Accept(); });
        TrackPropertyDraft(editor, Apply);

        void ShowError(string message) => editor.ErrorText = message;

        ValueTask Apply()
        {
            int submitted = ++request;
            return ApplyGuardedDraftAsync(editor,
                () => submitted == request && draft.CanEdit(editor.Control, section, ShowError) && draft.Admit(ShowError),
                value => draft.Commit(editor.Control, section, ShowError, (bool)value!),
                Accept);
        }

        void Accept()
        {
            editor.Accept(draft.Entry, draft.Field);
            readout.Refresh();
        }
    }

    private static void ChangePassword(TextBox field, IDesignValue entry, bool? value)
    {
        int attachment = field.Attachment;
        int revision = field.PasswordRevision + (field.PasswordDeclaration == value ? 0 : 1);
        if (value.HasValue) { entry.SetValue(field, value.Value); }
        else { entry.Reset(field); }
        if (field.Attachment != attachment) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (field.PasswordRevision != revision || field.PasswordDeclaration != value || field.Password != value.GetValueOrDefault())
        {
            throw new StaleHistoryException("The application changed Password during the edit.");
        }
    }

    private readonly record struct PasswordBasis(bool? Declared, bool? Saved, int Revision);

    private sealed class PasswordDraft
    {
        private readonly DesignerSession _session;
        private readonly int _attachment;
        private PasswordBasis _observed;

        internal PasswordDraft(DesignerSession session, TextBox field, IDesignValue entry)
        {
            _session = session;
            Field = field;
            Entry = entry;
            _attachment = field.Attachment;
            _observed = Read();
        }

        internal TextBox Field { get; }
        internal IDesignValue Entry { get; }

        internal PasswordBasis Read() => new(Field.PasswordDeclaration,
            (bool?)_session._document.Declaration(Field, _passwordMember)?.Value, Field.PasswordRevision);

        internal bool CanEdit(Control row, StackPanel section, Action<string> showError)
        {
            if (!_session.CanEdit(Field, row, section, showError, _passwordMember)) { return false; }
            if (Field.Attachment == _attachment) { return true; }
            showError(_retiredObjectMessage);
            return false;
        }

        internal bool Admit(Action<string> showError)
        {
            var basis = Read();
            if (basis == _observed) { return true; }
            _observed = basis;
            showError("The Password declaration changed. Review the draft and Apply again.");
            return false;
        }

        internal bool Commit(Control row, StackPanel section, Action<string> showError, bool? value)
        {
            if (!CanEdit(row, section, showError)) { return false; }
            bool committed = _session.EditValue(Field, _passwordMember, Entry, row, section, showError,
                () => ChangePassword(Field, Entry, value), ownerAttachment: _attachment);
            if (committed) { _observed = Read(); }
            return committed;
        }
    }

    private sealed class PasswordReadout : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly PasswordDraft _draft;
        private readonly StackPanel _section;
        private readonly Label _request = new() { Name = "PasswordDeclaration" };
        private readonly Label _saved = new() { Name = "SavedPassword", Visible = false };
        private readonly Label _effective = new() { Name = "EffectivePassword" };
        private PasswordState? _shown;

        internal PasswordReadout(DesignerSession session, PasswordDraft draft, StackPanel section)
        {
            _session = session;
            _draft = draft;
            _section = section;
            Controls.Add(_request);
            Controls.Add(_saved);
            Controls.Add(_effective);
        }

        internal Action<bool?>? UpdateChoice { get; set; }

        private bool Current => Parent is { } parent &&
            _session.IsInspectorControlCurrent(_draft.Field, parent == _section ? this : parent, _section);

        internal bool NeedsRefresh => Current && _shown != Read();
        private PasswordState Read() => new(_draft.Read(), _draft.Field.Password);

        internal void Refresh()
        {
            if (!Current) { return; }
            var state = Read();
            if (_shown == state) { return; }
            _shown = state;
            _request.Text = state.Basis.Declared.HasValue ? "Explicit: " + Caption(state.Basis.Declared.Value) : "Default: Plain";
            _saved.Visible = state.Basis.Saved != state.Basis.Declared;
            if (_saved.Visible)
            {
                _saved.Text = "Saved: " + (state.Basis.Saved is bool saved ? Caption(saved) : "Default");
            }
            _effective.Text = "Preview: " + Caption(state.Effective);
            UpdateChoice?.Invoke(state.Basis.Declared);
        }

        private readonly record struct PasswordState(PasswordBasis Basis, bool Effective);
    }

    private static string Caption(bool masked) => masked ? "Masked" : "Plain";

    private sealed class PasswordChoice : StackPanel
    {
        private readonly PasswordDraft _draft;
        private readonly StackPanel _section;
        private readonly PasswordReadout _readout;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyPassword", HorizontalAlignment = Alignment.Start };
        private readonly MenuItem _masked = new("Masked");
        private readonly MenuItem _plain = new("Plain");
        private readonly MenuItem _defaultChoice;
        private readonly Label _error = new() { Name = "PasswordError", Wrapping = TextWrapping.Wrap, Visible = false };
        private (Popup Popup, PasswordBasis Basis)? _opened;

        internal PasswordChoice(PasswordDraft draft, StackPanel section, PasswordReadout readout)
        {
            _draft = draft;
            _section = section;
            _readout = readout;
            _choice.OpenChoices = Open;
            _choice.Choices.Controls.Add(_masked);
            _choice.Choices.Controls.Add(_plain);
            _masked.Click += (_, _) => Choose(true);
            _plain.Click += (_, _) => Choose(false);
            readout.UpdateChoice = Present;

            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            Controls.Add(new Label { Text = nameof(TextBox.Password) });
            Controls.Add(_choice);
            Controls.Add(readout);
            Controls.Add(_error);
        }

        private void Present(bool? declared)
        {
            _choice.Text = declared is bool mask ? Caption(mask) : "Default";
            _masked.Checked = declared == true;
            _plain.Checked = declared == false;
            _defaultChoice.Checked = declared is null;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !_draft.CanEdit(this, _section, ShowError)) { return default; }
            _readout.Refresh();
            var basis = _draft.Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = (popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(bool? masked)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !_draft.CanEdit(this, _section, ShowError))
            {
                return default;
            }
            if (expected.Basis != _draft.Read())
            {
                ShowError("The Password declaration changed. Open the choices again.");
                return default;
            }
            return Commit(masked);
        }

        private ValueTask Commit(bool? value)
        {
            _ = _draft.Commit(this, _section, ShowError, value);
            _readout.Refresh();
            return default;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }
    }
}
