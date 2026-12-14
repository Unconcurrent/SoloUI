using SoloUI.Controls;
using Configuration = (SoloUI.Controls.ChartPlot Plot, SoloUI.Controls.ChartOptions Options);

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignValue<Chart, Configuration> _chartConfigurationMember =
        Chart.DesignInfo.Members.OfType<DesignValue<Chart, Configuration>>().Single();
    private ChartConfigurationRow? _chartConfigurationRow;

    private bool TryAddChartConfigurationRow(object owner, DesignMember member, StackPanel section)
    {
        if (owner is not Chart chart || !ReferenceEquals(member, _chartConfigurationMember) ||
            !_catalog.UsesStockChartConfigurationEditor)
        {
            return false;
        }
        _chartConfigurationRow = new(this, chart, section);
        section.Controls.Add(_chartConfigurationRow);
        return true;
    }

    private sealed class ChartConfigurationRow : StackPanel
    {
        private const string _runtimeMessage = "The live chart has a runtime override. Restore its startup configuration before editing.";
        private readonly DesignerSession _session;
        private readonly Chart _chart;
        private readonly StackPanel _section;
        private readonly ChartConfigurationEditor _draft;
        private readonly InspectorValueMode _mode;
        private Basis _observed;
        // A dirty draft advances to an observed basis only after refusing an Apply.
        private Basis _basis;

        internal ChartConfigurationRow(DesignerSession session, Chart chart, StackPanel section)
        {
            _session = session;
            _chart = chart;
            _section = section;
            var binding = ChartConfigurationEditor.Create();
            _draft = (ChartConfigurationEditor)binding.Editor;
            binding.Control.Name = "PropertyConfiguration";
            _mode = new("Configuration", "Default configuration") { Change = ChooseMode };
            Controls.Add(new Label { Text = "Configuration" });
            Controls.Add(binding.Control);
            Controls.Add(_mode);
            session.BindInspectorCompletion(binding.Control, () => ChooseMode(false), () => IsCurrent, Cancel, dirty: () => _draft.IsDirty);
            Accept(ReadBasis());
        }

        internal bool NeedsRefresh => IsCurrent && ReadBasis() != _observed;

        internal void Refresh()
        {
            if (IsCurrent) { Observe(ReadBasis()); }
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_chart, this, _section);

        private Basis ReadBasis()
        {
            // The Chart metadata supplies startup defaults even when the declaration is absent.
            bool declared = _chartConfigurationMember.TryGetDeclaredValue(_chart, out var startup);
            return new(_chart.Configuration, startup, declared);
        }

        private void Observe(Basis current)
        {
            _observed = current;
            _mode.Observe(current.Declared);
            if (current != _basis && !_draft.IsDirty) { Accept(current); }
        }

        private void Accept(Basis current, bool preserveDraft = false)
        {
            _observed = _basis = current;
            _mode.Observe(current.Declared);
            if (preserveDraft) { _draft.AcceptLive(current.Startup); }
            else { _draft.Value = current.Startup; }
        }

        private void ShowError(string message) => _draft.ErrorText = message;

        private bool CanEdit() => _session.CanEdit(_chart, this, _section, ShowError, _chartConfigurationMember);

        private void Cancel()
        {
            if (IsCurrent) { Accept(ReadBasis()); }
        }

        private void Apply()
        {
            if (!CanEdit()) { return; }
            var current = ReadBasis();
            Observe(current);
            if (!CheckBasis(current)) { return; }
            if (!_draft.IsDirty)
            {
                ShowError(string.Empty);
                return;
            }
            var proposed = _draft.ReadProposal();
            if (!CheckBasis(ReadBasis())) { return; }
            if (!proposed.IsSuccess)
            {
                ShowError(proposed.Error.Message);
                return;
            }
            Commit(() => _chartConfigurationMember.Set(_chart, proposed.Value), preserveDraft: true);
        }

        private bool CheckBasis(Basis current)
        {
            if (current.Live != current.Startup)
            {
                ShowError(_runtimeMessage);
                return false;
            }
            if (current == _basis) { return true; }
            _basis = current;
            _draft.Rebase(current.Startup);
            ShowError("The chart configuration changed. Review the ranges and press Enter again.");
            return false;
        }

        private ValueTask ChooseMode(bool useDefault)
        {
            if (!useDefault) { Apply(); }
            else if (CanEdit()) { Commit(() => _chartConfigurationMember.Reset(_chart)); }
            return default;
        }

        private void Commit(Action change, bool preserveDraft = false)
        {
            if (_session.EditValue(_chart, _chartConfigurationMember, _chartConfigurationMember, this, _section, ShowError, change))
            {
                Accept(ReadBasis(), preserveDraft);
            }
        }

        private readonly record struct Basis(Configuration Live, Configuration Startup, bool Declared);
    }
}
