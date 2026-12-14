using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignValue<DatePicker, ContinuousDateOnly> _dateValueMember =
        DatePicker.DesignInfo.Members.OfType<DesignValue<DatePicker, ContinuousDateOnly>>().Single();
    private static readonly DesignMember _dateCultureMember =
        DatePicker.DesignInfo.Members.Single(static member => member.Name == nameof(DatePicker.Culture));
    private DateValueRow? _dateValueRow;

    private bool TryAddDateValueRow(object owner, DesignMember member, StackPanel section)
    {
        if (owner is not DatePicker field || !ReferenceEquals(member, _dateValueMember) || !_catalog.UsesStockDateValueEditor)
        {
            return false;
        }
        _dateValueRow = new(this, field, section);
        section.Controls.Add(_dateValueRow);
        return true;
    }

    private bool RefuseMalformedDateCulture(object owner, DesignMember member, PropertyEditor editor, StackPanel section)
    {
        if (!ReferenceEquals(member, _dateCultureMember) || !_catalog.UsesStockCultureEditor || editor.Control is not TextBox text)
        {
            return false;
        }
        foreach (char character in text.Text)
        {
            if (!char.IsControl(character)) { continue; }
            if (CanEdit(owner, editor, section)) { editor.ErrorText = "Enter a culture name without control characters."; }
            return true;
        }
        return false;
    }

    private void OnInspectorDatePickerChanged(DatePicker owner) => _dateValueRow?.RefreshOwner(owner);

    private sealed class DateValueRow : StackPanel
    {
        private const string _stale = "The date presentation changed. Cancel this draft and enter the date again.";
        private readonly DesignerSession _session;
        private readonly DatePicker _owner;
        private readonly StackPanel _section;
        private readonly int _ownerAttachment;
        private readonly DatePicker _editor = new() { Name = "PropertyValue" };
        private readonly InspectorValueMode _mode;
        private Basis _basis;
        private string _accepted = string.Empty;

        internal DateValueRow(DesignerSession session, DatePicker owner, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _section = section;
            _ownerAttachment = owner.Attachment;
            _editor.CalendarAdmission = AdmitCalendar;
            _editor.CalendarDayPicked = Apply;
            _mode = new("Value", "Default date") { Change = ChooseMode };
            Controls.Add(new Label { Text = "Value" });
            Controls.Add(_editor);
            Controls.Add(_mode);
            session.BindInspectorCompletion(_editor, () => ChooseMode(false), () => IsCurrent, Cancel, dirty: () => IsDirty);
            Accept(ReadBasis());
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);
        private bool IsDirty => _editor.Text != _accepted;

        internal void RefreshOwner(DatePicker owner)
        {
            if (ReferenceEquals(owner, _owner) && IsCurrent && owner.Attachment == _ownerAttachment)
            {
                RefreshClean(ReadBasis());
            }
        }

        private Basis ReadBasis() => new(_owner.Value, _owner.Culture, _owner.CalendarMode, _owner.PresentationRevision);

        private void RefreshClean(Basis current)
        {
            if (!MatchesBasis(current) && !IsDirty && !_editor.HasOpenCalendar) { Accept(current); }
        }

        private void Accept(Basis current, bool preserveDraft = false)
        {
            _basis = current;
            if (!ReferenceEquals(_editor.Culture, current.Culture)) { _editor.Culture = current.Culture; }
            if (_editor.CalendarMode != current.Calendar) { _editor.CalendarMode = current.Calendar; }
            if (preserveDraft) { _editor.AcceptInspectorDraft(current.Value); }
            else { ((ICellEditor<ContinuousDateOnly>)_editor).Value = current.Value; }
            _mode.Observe(((IDesignValue)_dateValueMember).TryReadDeclared(_owner, out _));
            _accepted = _editor.Text;
            ShowError(string.Empty);
        }

        private void ShowError(string message) => _editor.ErrorText = message;

        private bool CanEdit()
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError, _dateValueMember)) { return false; }
            if (_owner.Attachment == _ownerAttachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private bool AdmitCalendar(bool choosing)
        {
            if (!CanEdit()) { return false; }
            var current = ReadBasis();
            if (!choosing) { RefreshClean(current); }
            return VerifyBasis(current);
        }

        private bool VerifyBasis(Basis current)
        {
            if (MatchesBasis(current)) { return true; }
            ShowError(_stale);
            return false;
        }

        private bool MatchesBasis(Basis current) => current == _basis && ReferenceEquals(current.Culture, _basis.Culture);

        private void Cancel()
        {
            if (CanEdit()) { Accept(ReadBasis()); }
        }

        private ValueTask ChooseMode(bool useDefault)
        {
            if (!useDefault) { Apply(); }
            else if (CanEdit()) { Commit(() => _dateValueMember.Reset(_owner)); }
            return default;
        }

        private void Apply()
        {
            if (!CanEdit()) { return; }
            var current = ReadBasis();
            RefreshClean(current);
            if (!VerifyBasis(current)) { return; }
            var proposed = _editor.ParseDraft();
            if (!CanEdit() || !VerifyBasis(ReadBasis())) { return; }
            if (!proposed.IsSuccess)
            {
                ShowError(proposed.Error!.Message);
                return;
            }
            Commit(() => _dateValueMember.Set(_owner, proposed.Value), preserveDraft: true);
        }

        private void Commit(Action change, bool preserveDraft = false)
        {
            if (_session.EditValue(_owner, _dateValueMember, _dateValueMember, this, _section, ShowError, change,
                ownerAttachment: _ownerAttachment))
            {
                Accept(ReadBasis(), preserveDraft);
            }
        }

        private readonly record struct Basis(ContinuousDateOnly Value, CultureInfo Culture, DateCalendar Calendar, long Revision);
    }
}
