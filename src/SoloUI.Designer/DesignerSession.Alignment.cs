using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _horizontalAlignment =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.HorizontalAlignment));
    private static readonly DesignMember _verticalAlignment =
        Control.DesignInfo.Members.Single(static member => member.Name == nameof(Control.VerticalAlignment));
    private readonly List<AlignmentRow> _alignmentRows = [];

    private static bool IsAlignmentMember(DesignMember member) =>
        ReferenceEquals(member, _horizontalAlignment) || ReferenceEquals(member, _verticalAlignment);

    private sealed class AlignmentRow : StackPanel
    {
        private static readonly Alignment[] _values = [Alignment.Start, Alignment.Center, Alignment.End, Alignment.Stretch];
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly bool _horizontal;
        private readonly InspectorChoiceField _choice = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _geometry = new();
        private readonly Label _override = new();
        private Basis _basis;
        private Placement _placement;
        private readonly MenuItem _default;
        private int _revision;
        private int? _opened;

        internal AlignmentRow(DesignerSession session, Control target, DesignMember member, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _member = member;
            _entry = entry;
            _section = section;
            _horizontal = ReferenceEquals(member, _horizontalAlignment);
            _choice.Name = "Property" + member.Name;
            _choice.OpenChoices = Open;
            foreach (var value in _values)
            {
                var command = new MenuItem(value.ToString());
                command.Click += (_, _) => Choose(value);
                _choice.Choices.Controls.Add(command);
            }

            _default = AddDefaultChoice(_choice, "Default alignment", () => Choose(null));
            _geometry.Name = "Arranged" + member.Name;
            _override.Name = "Override" + member.Name;
            Controls.Add(new Label { Text = _horizontal ? "Horizontal alignment" : "Vertical alignment" });
            Controls.Add(_choice);
            Controls.Add(_geometry);
            Controls.Add(_override);
            section.Controls.Add(this);
            ShowBasis(ReadBasis());
            ShowPlacement(ReadPlacement());
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        internal bool NeedsRefresh => IsCurrent && (ReadBasis() != _basis || ReadPlacement() != _placement);

        internal void RefreshSettled()
        {
            if (!IsCurrent) { return; }
            RefreshBasis();
            var current = ReadPlacement();
            if (current != _placement) { ShowPlacement(current); }
        }

        private Basis ReadBasis() => new((Alignment)_entry.Read(_target)!,
            _entry.TryReadDeclared(_target, out _), _target.Attachment);

        private Placement ReadPlacement()
        {
            var arrangement = _target.SettledAlignment;
            if (!_target.IsVisibleInTree || arrangement == AlignmentArrangement.None) { return default; }
            var bounds = _target.Bounds;
            var axis = _horizontal ? AlignmentArrangement.HorizontalOverride : AlignmentArrangement.VerticalOverride;
            var overridden = arrangement == AlignmentArrangement.Exact ? AlignmentArrangement.Exact : arrangement & axis;
            return new(true, _horizontal ? bounds.X : bounds.Y, _horizontal ? bounds.Width : bounds.Height, overridden,
                ReferenceEquals(_target.Surface?.Root, _target));
        }

        private void RefreshBasis()
        {
            var current = ReadBasis();
            if (current != _basis) { ShowBasis(current); }
        }

        private void ShowBasis(Basis basis)
        {
            _basis = basis;
            _revision++;
            _choice.Text = $"{basis.Value} ({(basis.Declared ? "Explicit" : "Default")})";
            _default.Checked = !basis.Declared;
            for (int index = 0; index < _values.Length; index++)
            {
                ((MenuItem)_choice.Choices.Controls[index]).Checked = basis.Declared && _values[index] == basis.Value;
            }
        }

        private void ShowPlacement(Placement placement)
        {
            _placement = placement;
            _geometry.Text = !placement.IsArranged ? "No arranged bounds" : _horizontal
                ? FormattableString.Invariant($"Arranged X {placement.Position:0.##}, width {placement.Length:0.##}")
                : FormattableString.Invariant($"Arranged Y {placement.Position:0.##}, height {placement.Length:0.##}");
            _override.Text = placement.Override switch
            {
                AlignmentArrangement.Exact when placement.IsSurfaceRoot => "Surface sets bounds",
                AlignmentArrangement.Exact when _target.Parent is not null => "Parent sets bounds",
                AlignmentArrangement.HorizontalOverride or AlignmentArrangement.VerticalOverride => "Parent sets alignment",
                _ => string.Empty,
            };
            _override.Visible = _override.Text.Length > 0;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!_session.CanEdit(_target, this, _section, ShowError) || _choice.Choices.IsOpen) { return default; }
            RefreshBasis();
            _opened = _revision;
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess)
            {
                _opened = null;
                ShowError(result.Error.Message);
            }
            return default;
        }

        private ValueTask Choose(Alignment? value)
        {
            int? opened = _opened;
            _opened = null;
            if (!opened.HasValue || !_session.CanEdit(_target, this, _section, ShowError)) { return default; }
            RefreshBasis();
            if (opened.Value != _revision)
            {
                ShowError("Alignment changed. Open the choices again.");
                return default;
            }

            _ = _session.EditValue(_target, _member, _entry, this, _section, ShowError, () =>
            {
                if (value is { } explicitValue) { _entry.SetValue(_target, explicitValue); }
                else { _entry.Reset(_target); }
            });
            RefreshBasis();
            return default;
        }

        private void ShowError(string message) => _session._status.Text = message;
        private readonly record struct Basis(Alignment Value, bool Declared, int Attachment);
        private readonly record struct Placement(bool IsArranged, float Position, float Length,
            AlignmentArrangement Override, bool IsSurfaceRoot);
    }
}
