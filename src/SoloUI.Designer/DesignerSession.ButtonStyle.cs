using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _styleMember =
        Button.DesignInfo.Members.Single(static member => member.Name == nameof(Button.Style));
    private ButtonStyleRow? _buttonStyleRow;

    private sealed class ButtonStyleRow : InspectorColumns
    {
        private readonly DesignerSession _session;
        private readonly Button _target;
        private readonly IDesignValue _value;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyStyle", HorizontalAlignment = Alignment.Start };
        private readonly Dictionary<ButtonStyle, MenuItem> _commands = [];
        private readonly MenuItem _default = new("Default style");
        private Basis _displayed;
        private int _revision;
        private InvocationBasis? _invoked;

        internal ButtonStyleRow(DesignerSession session, Button target, IDesignValue value, StackPanel section)
        {
            _session = session;
            _target = target;
            _value = value;
            _section = section;
            _choice.OpenChoices = Open;
            foreach (var style in Enum.GetValues<ButtonStyle>())
            {
                var command = new MenuItem(style.ToString()) { Name = "StyleChoice" + style };
                command.Click += (_, _) => Choose(style);
                _commands.Add(style, command);
                _choice.Choices.Controls.Add(command);
            }

            _default.Click += (_, _) => Choose(null);
            _choice.Choices.Controls.Add(_default);
            AddRow("Style", _choice);
            section.Controls.Add(this);
            Show(Read());
        }

        internal bool NeedsRefresh => IsCurrent && Read() != _displayed;

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);

        private Basis Read() => new(_target.Style, _value.TryReadDeclared(_target, out _), _target.Attachment);

        internal void Refresh()
        {
            if (NeedsRefresh) { Show(Read()); }
        }

        private void Show(Basis current)
        {
            _displayed = current;
            _revision++;
            _choice.Text = $"{current.Style} ({(current.Declared ? "Explicit" : "Default")})";
            _default.Checked = !current.Declared;
            foreach (var (style, command) in _commands) { command.Checked = current.Declared && style == current.Style; }
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError)) { return default; }
            Refresh();
            _invoked = new(_displayed, _revision);
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess)
            {
                _invoked = null;
                ShowError(result.Error.Message);
            }
            return default;
        }

        private ValueTask Choose(ButtonStyle? style)
        {
            var invoked = _invoked;
            _invoked = null;
            return invoked is { } expected ? Commit(expected, style) : default;
        }

        private ValueTask Commit(InvocationBasis expected, ButtonStyle? style)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError)) { return default; }
            if (expected.Revision != _revision || expected.State != Read())
            {
                Refresh();
                ShowError("The live Style changed. Open the choices again.");
                return default;
            }

            _ = _session.EditValue(_target, _styleMember, _value, this, _section, ShowError, () =>
            {
                if (style is { } declared) { _value.SetValue(_target, declared); }
                else { _value.Reset(_target); }
            });
            Refresh();
            return default;
        }

        private void ShowError(string message) => _session._status.Text = message;

        private readonly record struct Basis(ButtonStyle Style, bool Declared, int Attachment);
        private readonly record struct InvocationBasis(Basis State, int Revision);
    }
}
