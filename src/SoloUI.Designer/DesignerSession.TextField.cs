using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _fieldHint = FieldMember(nameof(TextField.Placeholder));
    private static readonly DesignMember _fieldError = FieldMember(nameof(TextField.ErrorText));
    private static readonly DesignMember _fieldReadOnly = FieldMember(nameof(TextField.ReadOnly));
    private static readonly DesignMember _fieldCharacters = FieldMember(nameof(TextField.VisibleCharacters));
    private readonly Dictionary<string, FieldRow> _textFieldRows = [];

    private static DesignMember FieldMember(string name) => TextField.DesignInfo.Members.Single(member => member.Name == name);

    private bool TryAddTextFieldRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not TextField field ||
            member != _fieldHint && member != _fieldError && member != _fieldReadOnly && member != _fieldCharacters)
        {
            return false;
        }

        bool stock = member == _fieldReadOnly ? _catalog.UsesStockBooleanEditor :
            member == _fieldCharacters ? _catalog.UsesStockIntegerEditor : _catalog.UsesStockStringEditor;
        try
        {
            var editor = stock ? null : CreatePropertyEditor(member, entry, ReadFieldValue(field, entry) ?? FieldDefault(member),
                multiline: false);
            if (!stock && editor is null)
            {
                section.Controls.Add(new Label { Text = member.Name + " (no registered editor)" });
                return true;
            }
            _textFieldRows.Add(member.Name, new FieldRow(this, field, member, entry, section, editor));
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
        return true;
    }

    private void OnInspectorTextFieldChanged(TextField field, string member)
    {
        if (ReferenceEquals(_selected, field) && _textFieldRows.TryGetValue(member, out var row)) { row.Refresh(); }
    }

    private static object FieldDefault(DesignMember member) =>
        member == _fieldReadOnly ? false : member == _fieldCharacters ? 20 : string.Empty;

    private static object? ReadFieldValue(TextField field, IDesignValue entry) =>
        entry.TryReadDeclared(field, out var result) ? result : null;

    private static long FieldRevision(TextField field, DesignMember member) =>
        member == _fieldHint ? field.PlaceholderRevision : member == _fieldError ? field.ErrorTextRevision :
        member == _fieldReadOnly ? field.ReadOnlyRevision : field.VisibleCharactersRevision;

    private FieldState ReadFieldState(TextField field, DesignMember member, IDesignValue entry) =>
        new(ReadFieldValue(field, entry), _document.Declaration(field, member)?.Value);

    private bool CanPublishField(TextField field, DesignMember member, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && !_showing.IsRetiring &&
        field.Attachment == attachment && !field.IsDisposingOrDisposed && IsLiveMemberOwner(field, member);

    private void PublishField(TextField field, DesignMember member, IDesignValue entry, int attachment,
        FieldState expected, FieldState desired, Func<bool>? rowCurrent = null)
    {
        long revision = FieldRevision(field, member);
        Verify(expected);
        if (!Equals(expected.Live, desired.Live) || member == _fieldReadOnly)
        {
            if (!Equals(expected.Live, desired.Live)) { revision = unchecked(revision + 1); }
            if (desired.Live is null) { entry.Reset(field); }
            else { entry.SetValue(field, desired.Live); }
            Verify(expected with { Live = desired.Live });
        }
        if (!Equals(expected.Saved, desired.Saved))
        {
            _document.Restore(field, member, desired.Saved is null ? null : new(field, member, desired.Saved));
        }
        OnInspectorTextFieldChanged(field, member.Name);

        void Verify(FieldState basis)
        {
            if (!CanPublishField(field, member, attachment) || rowCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (FieldRevision(field, member) != revision || ReadFieldState(field, member, entry) != basis)
            {
                throw new StaleHistoryException("The application changed " + member.Name + " during the edit.");
            }
        }
    }

    private readonly record struct FieldState(object? Live, object? Saved);
    private readonly record struct FieldBasis(long Revision, FieldState State);

    private sealed class FieldRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly TextField _field;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly PropertyEditor? _editor;
        private readonly TextField? _buffer;
        private readonly InspectorChoiceField? _choice;
        private readonly MenuItem? _editable;
        private readonly MenuItem? _readOnly;
        private readonly MenuItem? _defaultChoice;
        private readonly InspectorValueMode? _mode;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private FieldBasis _basis;
        private (Popup Popup, FieldBasis Basis)? _opened;
        private long _acceptedRevision;
        private int _request;
        private bool _committing;

        internal FieldRow(DesignerSession session, TextField field, DesignMember member, IDesignValue entry,
            StackPanel section, PropertyEditor? editor)
        {
            _session = session;
            _field = field;
            _member = member;
            _entry = entry;
            _section = section;
            _editor = editor;
            _attachment = field.Attachment;
            _state.Name = "TextFieldState" + member.Name;
            _error.Name = "TextFieldError" + member.Name;
            Controls.Add(new Label { Text = member.Name });
            Controls.Add(_state);

            if (editor is null && member == _fieldReadOnly)
            {
                _choice = new() { Name = "Property" + member.Name, HorizontalAlignment = Alignment.Start };
                _choice.OpenChoices = Open;
                _editable = new("Editable");
                _readOnly = new("Read only");
                _choice.Choices.Controls.Add(_editable);
                _choice.Choices.Controls.Add(_readOnly);
                _editable.Click += (_, _) => Choose(false);
                _readOnly.Click += (_, _) => Choose(true);
                _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
                Controls.Add(_choice);
            }
            else
            {
                var input = editor?.Control ?? (_buffer = member == _fieldError
                    ? new TextArea { VisibleLines = 3 } : member == _fieldCharacters
                        ? new NumericBox(StepCharacters) { VisibleCharacters = 10 } : new TextBox { VisibleCharacters = 18 });
                input.Name = "Property" + member.Name;
                session.BindInspectorCompletion(input, Apply, Current, Cancel, multiline: input is TextArea,
                    dirty: () => _buffer is { } buffer && buffer.Document.Revision != _acceptedRevision);
                Controls.Add(input);
                _mode = new(member.Name, member == _fieldCharacters ? "Default width" : "Unset") { Change = ChangeMode };
                Controls.Add(_mode);
            }
            Controls.Add(_error);
            section.Controls.Add(this);
            Accept();
            if (editor is not null) { session.TrackPropertyDraft(editor, Apply); }
        }

        private bool Current() => _session.IsInspectorControlCurrent(_field, this, _section);
        private FieldBasis Read() => new(FieldRevision(_field, _member), _session.ReadFieldState(_field, _member, _entry));

        private bool CanEdit()
        {
            if (!Current()) { return false; }
            if (_session.CanPublishField(_field, _member, _attachment)) { return true; }
            Error(_retiredObjectMessage);
            return false;
        }

        internal void Refresh()
        {
            if (!Current()) { return; }
            var current = Read();
            if (!_committing && _buffer is { } buffer && buffer.Document.Revision == _acceptedRevision)
            {
                Accept(current);
                return;
            }
            Present(current.State);
        }

        private void Present(FieldState state)
        {
            _mode?.Observe(state.Live is not null);
            _state.Text = "Live: " + Describe(state.Live) + " · Saved: " + Describe(state.Saved) +
                (_member == _fieldReadOnly ? " · Effective: " + Format(_field.ReadOnly) : "");
            if (_choice is { } choice)
            {
                choice.Text = state.Live is bool flag ? Format(flag) : "Default";
                _editable!.Checked = state.Live is false;
                _readOnly!.Checked = state.Live is true;
                _defaultChoice!.Checked = state.Live is null;
            }
        }

        private static string Describe(object? value) => value switch
        {
            null => "Unset",
            "" => "Explicit empty",
            string => "Explicit text",
            _ => "Explicit " + Format(value),
        };

        private static string Format(object value) => value is bool flag ? flag ? "Read only" : "Editable" :
            Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        private void Accept() => Accept(Read());

        private void Accept(FieldBasis basis, object? submitted = null)
        {
            _basis = basis;
            Present(basis.State);
            if (_buffer is { } buffer)
            {
                InspectorDraftText.Accept(buffer, Format(basis.State.Live ?? FieldDefault(_member)),
                    submitted is not null && Equals(submitted, basis.State.Live));
                _acceptedRevision = buffer.Document.Revision;
            }
        }

        private bool Admit()
        {
            if (!CanEdit()) { return false; }
            var current = Read();
            if (current == _basis) { return true; }
            _basis = current;
            Present(current.State);
            Error("The live or saved value changed. Review the value and confirm it again.");
            return false;
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            Accept();
            _editor?.Accept(_entry, _field);
            Error(string.Empty);
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            _request++;
            if (Admit() && Commit(null)) { _editor?.Accept(_entry, _field); }
            return default;
        }

        private void StepCharacters(NumericBox input, int steps)
        {
            if (!ReadCharacters(input.Text, out int count))
            {
                Error("Enter a positive whole number in the Int32 range.");
                return;
            }
            input.Text = Math.Clamp((long)count + steps, 1, int.MaxValue).ToString(CultureInfo.InvariantCulture);
            Error(string.Empty);
        }

        private static bool ReadCharacters(string text, out int count) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) && count > 0 && !text.Any(char.IsControl);

        private ValueTask Apply()
        {
            if (!Admit()) { return default; }
            int request = ++_request;
            if (_editor is { } editor)
            {
                var submitted = _basis;
                return _session.ApplyGuardedDraftAsync(editor, StillCurrent, Commit, () => editor.Accept(_entry, _field));

                bool StillCurrent()
                {
                    if (request != _request || !CanEdit()) { return false; }
                    var current = Read();
                    if (current == submitted) { return true; }
                    _basis = current;
                    Present(current.State);
                    Error("The live or saved value changed while the edit was pending.");
                    return false;
                }
            }

            string text = _buffer!.Text;
            if (_member != _fieldCharacters) { _ = Commit(text); }
            else if (ReadCharacters(text, out int count))
            {
                _ = Commit(count);
            }
            else { Error("Enter a positive whole number in the Int32 range."); }
            return default;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice is not { } choice || choice.Choices.IsOpen || !CanEdit()) { return default; }
            Accept();
            var opened = _basis;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(choice.Choices, choice, keyboard, invocation);
            if (!result.IsSuccess) { Error(result.Error.Message); }
            else if (choice.Choices.ShowingPopup is { IsOpen: true } popup) { _opened = (popup, opened); }
            return default;
        }

        private ValueTask Choose(bool? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice!.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            if (Read() != expected.Basis)
            {
                Error("The live or saved value changed. Open the choices again.");
                return default;
            }
            _ = Commit(value);
            return default;
        }

        private bool Commit(object? value)
        {
            var expected = Read().State;
            var desired = new FieldState(value, value);
            _committing = true;
            try
            {
                _session.PublishField(_field, _member, _entry, _attachment, expected, desired, Current);
                if (expected != desired)
                {
                    var field = _field;
                    var member = _member;
                    var entry = _entry;
                    int attachment = _attachment;
                    _session.RecordEdit(session => session.PublishField(field, member, entry, attachment, desired, expected),
                        session => session.PublishField(field, member, entry, attachment, expected, desired));
                }
                Accept(Read(), value);
                Error(string.Empty);
                return true;
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
            {
                if (Current()) { Error(failure.Message); }
                return false;
            }
            finally { _committing = false; }
        }

        private void Error(string message)
        {
            if (_editor is { } editor) { editor.ErrorText = message; }
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }
    }
}
