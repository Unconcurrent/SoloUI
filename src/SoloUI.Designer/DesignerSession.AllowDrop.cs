using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _allowDropMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.AllowDrop));
    private AllowDropRow? _allowDropRow;

    private bool TryAddAllowDropRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || !ReferenceEquals(member, _allowDropMember) || owner is not Control control)
        {
            return false;
        }
        _allowDropRow = new(this, control, entry, section);
        return true;
    }

    private void OnInspectorDropCapabilityChanged(Control target) => _allowDropRow?.RefreshTarget(target);

    private sealed class AllowDropRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Popup? _surfacePopup;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyAllowDrop", HorizontalAlignment = Alignment.Start };
        private readonly MenuItem _allow = new("Allow") { Name = "AllowDropChoiceAllow" };
        private readonly MenuItem _block = new("Block") { Name = "AllowDropChoiceBlock" };
        private readonly Label _authored = new() { Name = "AuthoredDropCapability" };
        private readonly Label _stock = new() { Name = "StockTextDropCapability" };
        private State _shown;
        private readonly MenuItem _default;
        private int _revision;
        private OpenChoice? _opened;

        internal AllowDropRow(DesignerSession session, Control target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _surfacePopup = target.Surface?.Root as Popup;
            _choice.OpenChoices = Open;
            _allow.Click += (_, _) => Choose(true);
            _block.Click += (_, _) => Choose(false);
            _choice.Choices.Controls.Add(_allow);
            _choice.Choices.Controls.Add(_block);
            _default = AddDefaultChoice(_choice, "Default drop handling", () => Choose(null));
            Controls.Add(new Label { Text = "AllowDrop" });
            Controls.Add(_choice);
            Controls.Add(new Label { Text = "After leaving F12" });
            Controls.Add(_authored);
            Controls.Add(_stock);
            section.Controls.Add(this);
            Show(Read());
            if (_surfacePopup is not null)
            {
                _surfacePopup.Opened += OnShowingChanged;
                _surfacePopup.Closed += OnShowingChanged;
            }
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        internal bool NeedsRefresh => IsCurrent && _shown != Read();

        private State Read()
        {
            bool? declared = _entry.TryReadDeclared(_target, out var value) ? (bool)value! : null;
            return new(new(declared, _target.Attachment), ReadCapability(declared));
        }

        private Capability ReadCapability(bool? declared)
        {
            if (_target.Surface?.Host is not { Native: not null, IsRetiring: false } || _target.Window != _session._original)
            {
                return new("unavailable", "unavailable");
            }
            if (!_target.IsEnabledInTree) { return new("disabled", "disabled"); }
            if (!_target.CanTakeInput) { return new("unavailable", "unavailable"); }
            return new(declared == true ? "eligible" : "off",
                _target is TextField { CanReceiveTextDrop: true } ? "eligible" : declared == false ? "blocked" : "unavailable");
        }

        internal void RefreshTarget(Control target)
        {
            if (ReferenceEquals(target, _target)) { Refresh(); }
        }

        private ValueTask OnShowingChanged(object? sender, EventArgs args)
        {
            Refresh();
            return default;
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var state = Read();
            if (_shown != state) { Show(state); }
        }

        private void Show(State state)
        {
            if (_shown.Basis != state.Basis) { _revision++; }
            _shown = state;
            _choice.Text = state.Basis.Declared switch
            {
                true => "Allow (Explicit)",
                false => "Block (Explicit)",
                null => "Default",
            };
            _default.Checked = state.Basis.Declared is null;
            _allow.Checked = state.Basis.Declared == true;
            _block.Checked = state.Basis.Declared == false;
            _authored.Text = $"Authored drag events: {state.Capability.Authored}";
            _stock.Text = $"Stock text: {state.Capability.Stock}";
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, revision);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(bool? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live AllowDrop declaration changed. Open the choices again.");
                return default;
            }
            return Commit(() =>
            {
                if (value is { } explicitValue) { _entry.SetValue(_target, explicitValue); }
                else { _entry.Reset(_target); }
            });
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_target, _allowDropMember, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _allowDropMember);
        private void ShowError(string message) => _session._status.Text = message;

        protected override void Dispose(bool disposing)
        {
            if (disposing && _surfacePopup is not null)
            {
                _surfacePopup.Opened -= OnShowingChanged;
                _surfacePopup.Closed -= OnShowingChanged;
            }
            base.Dispose(disposing);
        }

        private readonly record struct Basis(bool? Declared, int Attachment);
        private readonly record struct Capability(string Authored, string Stock);
        private readonly record struct State(Basis Basis, Capability Capability);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
