using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _tabIndexMember = InputMember(nameof(Control.TabIndex));
    private TabIndexRow? _tabIndexRow;

    private bool TryAddTabIndexRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _tabIndexMember) || owner is not Control control || !_catalog.UsesStockNullableIntegerEditor)
        {
            return false;
        }
        _tabIndexRow = new(this, control, entry, section);
        return true;
    }

    private sealed class TabIndexRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Label _order = new() { Name = "TabIndexOrder", Wrapping = TextWrapping.Wrap };
        private readonly NumericBox _input = new(Step) { Name = "PropertyTabIndex", Placeholder = "Unindexed" };
        private readonly InspectorValueMode _mode;
        private Basis _observed;
        private string _accepted = string.Empty;
        private bool _stale;

        internal TabIndexRow(DesignerSession session, Control target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _mode = new("TabIndex", "Unindexed") { Change = Commit };
            session.BindInspectorCompletion(_input, () => Commit(reset: false), () => IsCurrent, dirty: () => _input.Text != _accepted);
            _input.KeyDown += (_, args) =>
            {
                if (args.Handled || args.Key != Key.Escape || _input.Text == _accepted || !IsCurrent) { return default; }
                args.Handled = true;
                AcceptCurrent();
                return default;
            };
            Controls.Add(new Label { Text = "TabIndex" });
            Controls.Add(_order);
            Controls.Add(_input);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        internal bool NeedsRefresh => IsCurrent && Read() != _observed;

        private Basis Read() => new(_target.TabIndex, _target.Attachment, _target.Parent is not null);

        internal void RefreshTarget(Control target)
        {
            if (ReferenceEquals(_target, target)) { Refresh(); }
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (current == _observed) { return; }
            bool dirty = _input.Text != _accepted;
            _observed = current;
            ShowOrder();
            if (dirty) { _stale = true; }
            else { AcceptDraft(); }
        }

        private void ShowOrder()
        {
            _mode.Observe(_observed.Index.HasValue);
            string request = _observed.Index is { } index
                ? string.Create(CultureInfo.InvariantCulture, $"Explicit index {index}.") : "Unindexed.";
            string order = !_observed.HasParent ? "No sibling position."
                : _observed.Index.HasValue ? "Equal indices follow sibling order." : "Follows explicitly indexed siblings.";
            _order.Text = request + " " + order;
        }

        private void AcceptCurrent(bool keepDraft = false)
        {
            _observed = Read();
            ShowOrder();
            AcceptDraft(keepDraft);
        }

        private void AcceptDraft(bool keepDraft = false)
        {
            _accepted = InspectorDraftText.Accept(_input, _observed.Index?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                keepDraft);
            _input.ErrorText = string.Empty;
            _stale = false;
        }

        private ValueTask Commit(bool reset)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError, _tabIndexMember)) { return default; }
            Refresh();
            if (!reset && _stale)
            {
                _stale = false;
                ShowError("The live tab index changed. Review the value and press Enter again.");
                return default;
            }
            string text = _input.Text;
            if (reset || string.IsNullOrWhiteSpace(text)) { Edit(() => _entry.Reset(_target)); }
            else if (!text.Contains('\0', StringComparison.Ordinal) &&
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                Edit(() => _entry.SetValue(_target, index), index);
            }
            else
            {
                ShowError("Enter a signed 32-bit integer, or leave blank for no index.");
            }
            return default;
        }

        private void ShowError(string message) => _input.ErrorText = message;

        private static void Step(NumericBox input, int steps)
        {
            int index = 0;
            if (!string.IsNullOrWhiteSpace(input.Text) &&
                !int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
            {
                input.ErrorText = "Enter a signed 32-bit integer.";
                return;
            }
            input.Text = Math.Clamp((long)index + steps, int.MinValue, int.MaxValue).ToString(CultureInfo.InvariantCulture);
            input.ErrorText = string.Empty;
        }

        private void Edit(Action change, int? submitted = null)
        {
            if (_session.EditValue(_target, _tabIndexMember, _entry, this, _section, ShowError, change))
            {
                AcceptCurrent(keepDraft: submitted.HasValue && submitted == _target.TabIndex);
            }
        }

        private readonly record struct Basis(int? Index, int Attachment, bool HasParent);
    }
}
