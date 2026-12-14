using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _progressValueMember =
        ProgressBar.DesignInfo.Members.Single(member => member.Name == nameof(ProgressBar.Value));
    private static readonly DesignMember _progressModeMember =
        ProgressBar.DesignInfo.Members.Single(member => member.Name == nameof(ProgressBar.IsIndeterminate));
    private const string _progressChangedMessage = "The live or saved progress setting changed. Review the draft and Apply again.";
    private const string _progressSupersededMessage = "The application changed this progress setting during the edit.";
    private ProgressValueRow? _progressValueRow;
    private BooleanChoiceRow? _progressModeRow;

    private bool TryAddProgressModeRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || !ReferenceEquals(member, _progressModeMember) || owner is not ProgressBar bar)
        {
            return false;
        }
        _progressModeRow = new(this, bar, member, entry, section, "Determinate", "Indeterminate");
        return true;
    }

    private bool TryAddProgressValueRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockDoubleEditor || !ReferenceEquals(member, _progressValueMember) || owner is not ProgressBar bar)
        {
            return false;
        }
        _progressValueRow = new(this, bar, entry, section);
        return true;
    }

    private void OnInspectorProgressChanged(ProgressBar bar, string member)
    {
        if (member == nameof(ProgressBar.Value)) { _progressValueRow?.RefreshOwner(bar); }
        else { _progressModeRow?.RefreshOwner(bar); }
    }

    private static bool IsProgressMember(DesignMember member) =>
        ReferenceEquals(member, _progressValueMember) || ReferenceEquals(member, _progressModeMember);

    private ProgressDraft? BeginProgressDraft(object owner, DesignMember member) =>
        owner is ProgressBar bar && IsProgressMember(member) ? new(this, bar, member) : null;

    private ProgressBasis ReadProgressBasis(ProgressBar bar, DesignMember member) =>
        new(ReadProgressRevision(bar, member), _document.Declaration(bar, member));

    private static int ReadProgressRevision(ProgressBar bar, DesignMember member) =>
        ReferenceEquals(member, _progressValueMember) ? bar.ValueRevision : bar.ModeRevision;

    private static bool ChangeProgress(ProgressBar bar, DesignMember member, IDesignValue entry, object? proposed, bool reset)
    {
        int attachment = bar.Attachment;
        object? expected = reset ? ReferenceEquals(member, _progressValueMember) ? 0d : false : proposed;
        int expectedRevision = ReadProgressRevision(bar, member);
        if (!Equals(entry.Read(bar), expected)) { expectedRevision = unchecked(expectedRevision + 1); }
        if (reset) { entry.Reset(bar); }
        else { entry.SetValue(bar, proposed); }
        return bar.Attachment == attachment && expectedRevision == ReadProgressRevision(bar, member) && Equals(entry.Read(bar), expected);
    }

    private bool EditProgress(ProgressBar bar, DesignMember member, IDesignValue entry, Control row, StackPanel section,
        Action<string> showError, object? proposed, bool reset, int attachment)
    {
        if (bar.Attachment != attachment) { showError(_retiredObjectMessage); return false; }
        return EditValue(bar, member, entry, row, section, showError, () =>
        {
            if (!ChangeProgress(bar, member, entry, proposed, reset))
            {
                throw new InvalidOperationException(bar.Attachment == attachment ? _progressSupersededMessage : _retiredObjectMessage);
            }
        }, ownerAttachment: attachment);
    }

    private readonly record struct ProgressBasis(int Revision, DesignDeclaration? Saved);

    private sealed class ProgressDraft(DesignerSession session, ProgressBar bar, DesignMember member)
    {
        private readonly int _attachment = bar.Attachment;
        private ProgressBasis _basis = session.ReadProgressBasis(bar, member);

        internal bool Refuse(Action<string> showError, bool reset = false)
        {
            if (bar.Attachment != _attachment) { showError(_retiredObjectMessage); return true; }
            var current = session.ReadProgressBasis(bar, member);
            if (reset || current == _basis) { return false; }
            _basis = current;
            showError(_progressChangedMessage);
            return true;
        }

        internal bool Commit(IDesignValue entry, Control row, StackPanel section, Action<string> showError, object? proposed, bool reset)
        {
            if (Refuse(showError, reset)) { return false; }
            bool accepted = session.EditProgress(bar, member, entry, row, section, showError, proposed, reset, _attachment);
            _basis = session.ReadProgressBasis(bar, member);
            return accepted;
        }
    }

    private sealed class ProgressValueRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ProgressBar _bar;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly NumericBox _text = new(Step) { Name = "PropertyValue" };
        private readonly InspectorValueMode _mode;
        private readonly Label _state = new() { Name = "ProgressValueState", Wrapping = TextWrapping.Wrap };
        private ProgressBasis _basis;
        private string _clean = string.Empty;
        private bool _committing;

        internal ProgressValueRow(DesignerSession session, ProgressBar bar, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _bar = bar;
            _entry = entry;
            _section = section;
            _attachment = bar.Attachment;
            _mode = new("Value", "Default (0)") { Change = Commit };
            session.BindInspectorCompletion(_text, () => Commit(reset: false), () => IsCurrent, dirty: () => _text.Text != _clean);
            _text.KeyDown += (_, args) => HandleKey(args);
            Controls.Add(new Label { Text = "Value (determinate fraction)" });
            Controls.Add(_state);
            Controls.Add(_text);
            Controls.Add(_mode);
            section.Controls.Add(this);
            ReadCurrent(replaceText: true);
        }

        private bool IsCurrent => _bar.Attachment == _attachment && _session.IsInspectorControlCurrent(_bar, this, _section);

        internal void RefreshOwner(ProgressBar bar)
        {
            if (!ReferenceEquals(bar, _bar) || _committing || !IsCurrent) { return; }
            if (_text.Text == _clean) { ReadCurrent(replaceText: true); }
            else { ShowState(_session.ReadProgressBasis(_bar, _progressValueMember)); }
        }

        private ValueTask HandleKey(KeyEventArgs args)
        {
            if (args.Handled || args.IsRepeat) { return default; }
            if (args.Key == Key.Escape && IsCurrent)
            {
                args.Handled = true;
                ReadCurrent(replaceText: true);
                ShowError(string.Empty);
            }
            return default;
        }

        private ValueTask Commit(bool reset)
        {
            if (_committing || !_session.CanEdit(_bar, this, _section, ShowError, _progressValueMember)) { return default; }
            if (_bar.Attachment != _attachment) { ShowError(_retiredObjectMessage); return default; }
            var current = _session.ReadProgressBasis(_bar, _progressValueMember);
            if (!reset && current != _basis)
            {
                ReadCurrent(replaceText: false);
                ShowError(_progressChangedMessage);
                return default;
            }
            double proposed = 0;
            if (!reset && !TryReadFraction(_text.Text, out proposed, out var error))
            {
                ShowError(error);
                return default;
            }
            _committing = true;
            try
            {
                bool accepted = _session.EditProgress(_bar, _progressValueMember, _entry, this, _section,
                    ShowError, proposed, reset, _attachment);
                if (IsCurrent) { ReadCurrent(replaceText: accepted, submitted: reset ? null : proposed); }
            }
            finally { _committing = false; }
            return default;
        }

        private void ReadCurrent(bool replaceText, double? submitted = null)
        {
            _basis = _session.ReadProgressBasis(_bar, _progressValueMember);
            if (replaceText) { _clean = InspectorDraftText.Accept(_text, Format(_bar.Value), submitted == _bar.Value); }
            ShowState(_basis);
        }

        private void ShowState(ProgressBasis basis)
        {
            _mode.Observe(_entry.TryReadDeclared(_bar, out _));
            string saved = basis.Saved?.Value is double value ? Format(value) : "Default (0)";
            _state.Text = $"Live: {Format(_bar.Value)} · Saved: {saved}";
        }

        private void ShowError(string error) => _text.ErrorText = error;

        private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static void Step(NumericBox field, int steps)
        {
            if (TryReadFraction(field.Text, out double value, out string error))
            {
                field.Text = Format(Math.Clamp(value + steps * .01, 0, 1));
            }
            field.ErrorText = error;
        }

        private static bool TryReadFraction(string text, out double value, out string error)
        {
            value = 0;
            if (text.Contains('\0', StringComparison.Ordinal) ||
                !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                !double.IsFinite(value))
            {
                error = "Enter a complete finite number.";
                return false;
            }
            if (value == 0 && HasNonzeroSignificand(text))
            {
                error = "The fraction is too small to represent as a nonzero value.";
                return false;
            }
            if (value is < 0 or > 1)
            {
                error = "Enter a fraction from 0 to 1.";
                return false;
            }
            error = string.Empty;
            return true;
        }

    }

    private static bool HasNonzeroSignificand(string text)
    {
        foreach (char digit in text)
        {
            if (digit is 'e' or 'E') { break; }
            if (digit is >= '1' and <= '9') { return true; }
        }
        return false;
    }
}
