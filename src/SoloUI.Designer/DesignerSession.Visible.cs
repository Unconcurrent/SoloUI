using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _visibleMember =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.Visible));
    private VisibleRow? _visibleRow;

    private bool TryAddVisibleRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockBooleanEditor || !ReferenceEquals(member, _visibleMember) || owner is not Control target)
        {
            return false;
        }
        _visibleRow = new(this, target, entry, section);
        return true;
    }

    private sealed class VisibleRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly Popup? _surfacePopup;
        private readonly Label _feedback = new() { Name = "EffectiveVisible" };
        private readonly InspectorChoiceField? _choice;
        private readonly Label? _request;
        private readonly MenuItem? _visible;
        private readonly MenuItem? _hidden;
        private readonly MenuItem? _default;
        private State _shown;
        private int _revision;
        private OpenChoice? _opened;

        internal VisibleRow(DesignerSession session, Control target, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _entry = entry;
            _section = section;
            _surfacePopup = target.Surface?.Root as Popup;
            Controls.Add(new Label { Text = "Visible" });
            if (target is SoloUI.Window or Popup)
            {
                _request = new() { Name = "RequestedVisible" };
                Controls.Add(_request);
            }
            else
            {
                _choice = new() { Name = "PropertyVisible", HorizontalAlignment = Alignment.Start, OpenChoices = Open };
                _visible = new("Visible") { Name = "VisibleChoiceVisible" };
                _hidden = new("Hidden") { Name = "VisibleChoiceHidden" };
                _visible.Click += (_, _) => Choose(true);
                _hidden.Click += (_, _) => Choose(false);
                _choice.Choices.Controls.Add(_visible);
                _choice.Choices.Controls.Add(_hidden);
                _default = new("Default visibility");
                _default.Click += (_, _) => Choose(null);
                _choice.Choices.Controls.Add(_default);
                Controls.Add(_choice);
            }
            Controls.Add(_feedback);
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
            return new(new(declared, _target.Attachment), ReadPresentation());
        }

        private string ReadPresentation()
        {
            if (_target is Window window)
            {
                return window.Host is { Native: not null, IsRetiring: false } ? "Window shown" : "Window closed";
            }
            if (_target is Popup root) { return root.IsOpen ? "Popup shown" : "Popup closed"; }
            var popup = _target.Surface?.Root as Popup;
            if (popup is { IsOpen: false }) { return "Popup closed"; }
            if (_target.Window != _session._original) { return "Detached"; }
            if (_target.IsVisibleInTree) { return popup is null ? "Visible in preview" : "Visible in popup"; }
            if (!_target.Visible) { return "Hidden"; }
            for (var ancestor = _target.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (!ancestor.Visible) { return "Hidden by ancestor"; }
            }
            return "Hidden by presentation";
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
            string request = state.Basis.Declared switch
            {
                true => "Visible (Explicit)",
                false => "Hidden (Explicit)",
                null => "Visible (Default)",
            };
            if (_choice is { } choice)
            {
                choice.Text = request;
                _visible!.Checked = state.Basis.Declared == true;
                _hidden!.Checked = state.Basis.Declared == false;
                _default!.Checked = state.Basis.Declared is null;
            }
            else
            {
                _request!.Text = request;
            }
            _feedback.Text = state.Presentation;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            var choice = _choice!;
            if (choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(choice.Choices, choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (choice.Choices.ShowingPopup is { IsOpen: true } popup)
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
                !ReferenceEquals(_choice!.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live Visible declaration changed. Open the choices again.");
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
            _ = _session.EditValue(_target, _visibleMember, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _visibleMember);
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
        private readonly record struct State(Basis Basis, string Presentation);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
