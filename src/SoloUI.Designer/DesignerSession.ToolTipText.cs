using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _toolTipTextMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.ToolTipText));
    private ToolTipTextRow? _toolTipTextRow;

    private void OnInspectorToolTipTextChanged(Control control) => _toolTipTextRow?.RefreshTarget(control);

    private bool TryAddToolTipTextRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockStringEditor || !ReferenceEquals(member, _toolTipTextMember) || owner is not Control control)
        {
            return false;
        }

        _toolTipTextRow = new(this, control, entry, section);
        return true;
    }

    private sealed class ToolTipTextRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly int _attachment;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Label _caption = new() { Name = "ToolTipTextDeclaration" };
        private readonly TextBox _input = new() { Name = "PropertyToolTipText" };
        private readonly InspectorValueMode _mode;
        private string? _observed;
        private long _acceptedRevision;
        private bool _stale;

        internal ToolTipTextRow(DesignerSession session, Control target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _attachment = target.Attachment;
            _entry = entry;
            _section = section;
            _mode = new("ToolTipText", "Unset") { Change = Commit };
            session.BindInspectorCompletion(_input, () => Commit(reset: false),
                () => session.IsInspectorControlCurrent(target, this, section), Cancel, dirty: () => Dirty);
            Controls.Add(_caption);
            Controls.Add(_input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            _observed = target.ToolTipText;
            ShowDeclaration();
            AcceptCurrent();
        }

        private bool Dirty => _input.Document.Revision != _acceptedRevision;

        internal void RefreshTarget(Control target)
        {
            if (ReferenceEquals(target, _target) && _target.Attachment == _attachment &&
                _session.IsInspectorControlCurrent(target, this, _section))
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            var live = _target.ToolTipText;
            if (live == _observed) { return; }
            _observed = live;
            ShowDeclaration();
            if (Dirty) { _stale = true; }
            else { AcceptCurrent(); }
        }

        private void ShowDeclaration()
        {
            _mode.Observe(_observed is not null);
            _caption.Text = _observed == string.Empty ? "Tooltip text (empty)" : "Tooltip text";
        }

        private void Cancel()
        {
            Refresh();
            AcceptCurrent();
            ShowError(string.Empty);
        }

        private void AcceptCurrent()
        {
            _input.Text = _observed ?? string.Empty;
            _acceptedRevision = _input.Document.Revision;
            _stale = false;
        }

        private ValueTask Commit(bool reset)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError)) { return default; }
            if (_target.Attachment != _attachment)
            {
                ShowError(_retiredObjectMessage);
                return default;
            }
            Refresh();
            if (!reset && _stale)
            {
                _stale = false;
                ShowError("The live tooltip text changed. Review the draft and press Enter again.");
                return default;
            }

            // An untouched editor preserves hard breaks hidden by the single-line view.
            string text = Dirty ? _input.Text : _observed ?? string.Empty;
            if (_session.EditValue(_target, _toolTipTextMember, _entry, this, _section, ShowError, () =>
            {
                if (reset) { _entry.Reset(_target); }
                else { _entry.SetValue(_target, text); }
            }))
            {
                Refresh();
                AcceptCurrent();
            }
            return default;
        }

        private void ShowError(string text) => _input.ErrorText = text;
    }
}
