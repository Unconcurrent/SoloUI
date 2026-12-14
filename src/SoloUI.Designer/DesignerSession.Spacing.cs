using System.Globalization;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _stackSpacing =
        StackPanel.DesignInfo.Members.Single(static member => member.Name == nameof(StackPanel.Spacing));
    private SpacingRow? _spacingRow;

    private bool TryAddSpacingRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockSpacingEditor || !ReferenceEquals(member, _stackSpacing) || owner is not StackPanel stack)
        {
            return false;
        }

        _spacingRow = new(this, stack, entry, section);
        return true;
    }

    private sealed class SpacingRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly StackPanel _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly NumericBox _input;
        private readonly InspectorValueMode _mode;
        private readonly ICellEditor<float?> _draft;
        private readonly PropertyEditor _binding;
        private readonly Label _effective = new() { Name = "EffectiveSpacing" };
        private Basis _observed;
        private float _shownEffective = float.NaN;
        private string _acceptedText = string.Empty;
        private int _liveRevision;
        private int _draftRevision;
        private int _request;

        internal SpacingRow(DesignerSession session, StackPanel target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            var draft = PrimitiveEditors.Spacing();
            _draft = draft.Editor;
            _input = (NumericBox)draft.Control;
            _input.Name = "PropertySpacing";
            _input.Placeholder = "Use theme spacing";
            _binding = new CellPropertyEditor<float?>(new(this, _draft), liveText: false, draftRevision: null);
            _mode = new("Spacing", "Theme spacing") { Change = inherit => inherit ? Reset() : Apply() };
            session.BindInspectorCompletion(_input, Apply, () => IsCurrent, () => AcceptCurrent(),
                dirty: () => _input.Text != _acceptedText);
            Controls.Add(new Label { Text = "Spacing" });
            Controls.Add(_effective);
            Controls.Add(_input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        private Basis Read() => new(_target.Spacing, _target.Attachment);

        internal bool NeedsRefresh => IsCurrent && (Read() != _observed || _target.EffectiveSpacing != _shownEffective);

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var now = Read();
            float effective = _target.EffectiveSpacing;
            bool changed = now != _observed;
            if (changed)
            {
                _observed = now;
                _liveRevision++;
                if (_input.Text == _acceptedText) { AcceptDraft(); }
            }
            if (changed || effective != _shownEffective)
            {
                _mode.Observe(now.Value.HasValue);
                _shownEffective = effective;
                string origin = now.Value.HasValue ? "Explicit" : "Theme";
                _effective.Text = string.Create(CultureInfo.InvariantCulture, $"{origin}: {effective:R} logical units");
            }
        }

        private void AcceptCurrent(bool keepDraft = false)
        {
            Refresh();
            AcceptDraft(keepDraft);
        }

        private void AcceptDraft(bool keepDraft = false)
        {
            _draftRevision = _liveRevision;
            if (keepDraft && _draft is IInspectorDraft<float?> accepted) { accepted.Accept(_observed.Value); }
            else { _draft.Value = _observed.Value; }
            _acceptedText = _input.Text;
            _draft.ErrorText = string.Empty;
        }

        private ValueTask Apply()
        {
            if (!_session.CanEdit(_target, _binding, _section)) { return default; }
            Refresh();
            if (_draftRevision != _liveRevision)
            {
                _draftRevision = _liveRevision;
                _draft.ErrorText = "The live spacing changed. Review the value and press Enter again.";
                return default;
            }

            int request = ++_request;
            return _session.ApplyAsync(_target, _stackSpacing, _entry, _binding, _section,
                () => request == _request, () => AcceptCurrent(keepDraft: true));
        }

        private ValueTask Reset()
        {
            _request++;
            if (_session.EditValue(_target, _stackSpacing, _entry, _binding, _section, () => _entry.Reset(_target)))
            {
                AcceptCurrent();
            }
            return default;
        }

        private readonly record struct Basis(float? Value, int Attachment);
    }
}
