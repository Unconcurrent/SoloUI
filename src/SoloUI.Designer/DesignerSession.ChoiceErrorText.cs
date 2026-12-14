using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private ChoiceErrorTextRow? _choiceErrorTextRow;

    private bool TryAddChoiceErrorTextRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, ChoiceControl.ErrorTextMember) || !_catalog.UsesStockStringEditor ||
            owner is not ChoiceControl choice)
        {
            return false;
        }
        _choiceErrorTextRow = new(this, choice, entry, section);
        return true;
    }

    private void OnInspectorChoiceErrorTextChanged(ChoiceControl choice) => _choiceErrorTextRow?.RefreshTarget(choice);

    private sealed class ChoiceErrorTextRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ChoiceControl _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly Label _caption = new() { Name = "ChoiceErrorTextDeclaration" };
        private readonly TextArea _input = new() { Name = "PropertyErrorText", VisibleLines = 3 };
        private readonly InspectorValueMode _mode;
        private string? _observed;
        private long _acceptedRevision;
        private bool _stale;

        internal ChoiceErrorTextRow(DesignerSession session, ChoiceControl target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _attachment = target.Attachment;
            _mode = new("ErrorText", "Unset") { Change = Commit };
            _input.ToolTipText = "Control+Enter saves the edit. Escape discards the draft.";
            session.BindInspectorCompletion(_input, () => Commit(reset: false),
                () => session.IsInspectorControlCurrent(target, this, section), Cancel, multiline: true, dirty: () => Dirty);
            Controls.Add(_caption);
            Controls.Add(_input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            RefreshDeclaration(Read());
            AcceptDraft();
        }

        private bool Dirty => _input.Document.Revision != _acceptedRevision;

        private string? Read() => _entry.TryReadDeclared(_target, out var value) ? (string)value! : null;

        internal void RefreshTarget(ChoiceControl choice)
        {
            if (ReferenceEquals(choice, _target) && _target.Attachment == _attachment &&
                _session.IsInspectorControlCurrent(_target, this, _section))
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            string? live = Read();
            if (live == _observed) { return; }
            RefreshDeclaration(live);
            if (Dirty) { _stale = true; }
            else { AcceptDraft(); }
        }

        private void RefreshDeclaration(string? live)
        {
            _observed = live;
            _mode.Observe(live is not null);
            _caption.Text = live switch
            {
                "" => "ErrorText (empty)",
                _ => "ErrorText",
            };
        }

        private void AcceptDraft()
        {
            _input.Text = _observed ?? string.Empty;
            _acceptedRevision = _input.Document.Revision;
            _input.ErrorText = string.Empty;
            _stale = false;
        }

        private void Cancel()
        {
            Refresh();
            AcceptDraft();
        }

        private ValueTask Commit(bool reset)
        {
            var member = ChoiceControl.ErrorTextMember;
            if (!_session.CanEdit(_target, this, _section, ShowError, member)) { return default; }
            if (_target.Attachment != _attachment)
            {
                ShowError(_retiredObjectMessage);
                return default;
            }
            Refresh();
            if (!reset && _stale)
            {
                _stale = false;
                ShowError("The live error text changed. Review the draft and confirm it again.");
                return default;
            }
            string text = Dirty ? _input.Text : _observed ?? string.Empty;
            if (_session.EditValue(_target, member, _entry, this, _section, ShowError, () =>
            {
                if (reset) { _entry.Reset(_target); }
                else { _entry.SetValue(_target, text); }
            }))
            {
                RefreshDeclaration(Read());
                AcceptDraft();
            }
            return default;
        }

        private void ShowError(string text) => _input.ErrorText = text;
    }
}
