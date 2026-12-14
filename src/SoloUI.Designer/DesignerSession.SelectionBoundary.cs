using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _selectionBoundaryMember =
        Control.DesignInfo.Members.Single(member => member.Name == nameof(Control.SelectionBoundary));
    private SelectionBoundaryRow? _selectionBoundaryRow;

    private bool TryAddSelectionBoundaryRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _selectionBoundaryMember) || !_catalog.UsesStockSelectionBoundaryEditor ||
            owner is not Control target)
        {
            return false;
        }
        _selectionBoundaryRow = new(this, target, entry, section);
        return true;
    }

    private void OnInspectorSelectionBoundaryChanged(Control control) => _selectionBoundaryRow?.RefreshOwner(control);

    private sealed class SelectionBoundaryRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _owner;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertySelectionBoundary", HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Name = "SelectionBoundaryError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (TextSelectionBoundary Value, MenuItem Command)[] _choices;
        private Policy _shown;
        private readonly MenuItem _default;
        private int _declarationRevision;
        private OpenChoice? _opened;

        internal SelectionBoundaryRow(DesignerSession session, Control owner, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _owner = owner;
            _entry = entry;
            _section = section;
            _attachment = owner.Attachment;
            _choice.OpenChoices = Open;
            _choices = Enum.GetValues<TextSelectionBoundary>().Select(value => (value, AddChoice(value))).ToArray();
            _default = AddDefaultChoice(_choice, "Inherit selection boundary", () => Choose(null));
            Controls.Add(new Label { Text = "Local selection boundary" });
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Show(Read());
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_owner, this, _section);
        internal bool NeedsRefresh => IsCurrent && _shown != Read();

        internal void RefreshOwner(Control owner)
        {
            if (ReferenceEquals(owner, _owner)) { Refresh(); }
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var live = Read();
            if (live != _shown) { Show(live); }
        }

        private Policy Read() => new(_entry.TryReadDeclared(_owner, out var value) ? (TextSelectionBoundary?)value : null,
            _owner.SelectionBoundary);

        private void Show(Policy policy)
        {
            if (policy.Declared != _shown.Declared) { _declarationRevision++; }
            _shown = policy;
            _choice.Text = (policy.Declared is null ? "Default: " : "Explicit: ") + LabelFor(policy.Resolved);
            _default.Checked = policy.Declared is null;
            foreach (var (value, command) in _choices) { command.Checked = policy.Declared == value; }
        }

        private static string LabelFor(TextSelectionBoundary value) => value switch
        {
            TextSelectionBoundary.ControlAndChildren => "Control and children",
            TextSelectionBoundary.ControlOnly => "Control only",
            _ => value.ToString(),
        };

        private MenuItem AddChoice(TextSelectionBoundary value)
        {
            var command = new MenuItem(LabelFor(value)) { Name = "SelectionBoundaryChoice" + value };
            command.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(command);
            return command;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _declarationRevision;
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

        private ValueTask Choose(TextSelectionBoundary? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }

            Refresh();
            if (expected.DeclarationRevision != _declarationRevision)
            {
                ShowError("The live selection boundary changed. Open the choices again.");
                return default;
            }
            return Commit(() =>
            {
                if (value is { } explicitValue) { _entry.SetValue(_owner, explicitValue); }
                else { _entry.Reset(_owner); }
            });
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_owner, _selectionBoundaryMember, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit()
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError)) { return false; }
            if (_owner.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Policy(TextSelectionBoundary? Declared, TextSelectionBoundary Resolved);
        private readonly record struct OpenChoice(Popup Popup, int DeclarationRevision);
    }
}
