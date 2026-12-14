using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _barOrientation = OrientationMember(ScrollBar.DesignInfo);
    private static readonly DesignMember _separatorOrientation = OrientationMember(Separator.DesignInfo);
    private static readonly DesignMember _splitOrientation = OrientationMember(SplitView.DesignInfo);
    private static readonly DesignMember _stackOrientation = OrientationMember(StackPanel.DesignInfo);
    private OrientationRow? _orientationRow;

    private static DesignMember OrientationMember(DesignTable table) =>
        table.Members.Single(static member => member.Name == nameof(ScrollBar.Orientation));

    private bool TryAddOrientationRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!_catalog.UsesStockOrientationEditor || owner is not Control target || !IsOrientationMember(member)) { return false; }
        _orientationRow = new(this, target, member, entry, section);
        return true;
    }

    private static bool IsOrientationMember(DesignMember member) =>
        ReferenceEquals(member, _barOrientation) || ReferenceEquals(member, _separatorOrientation) ||
        ReferenceEquals(member, _splitOrientation) || ReferenceEquals(member, _stackOrientation);

    private sealed class OrientationRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Control _target;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyOrientation", HorizontalAlignment = Alignment.Start };
        private readonly Label _host = new() { Name = "HostOrientation" };
        private readonly MenuItem _horizontal;
        private readonly MenuItem _vertical;
        private Basis _shown;
        private Orientation? _shownHost;
        private readonly MenuItem _default;
        private int _revision;
        private OpenChoice? _opened;

        internal OrientationRow(DesignerSession session, Control target, DesignMember member, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _target = target;
            _member = member;
            _entry = entry;
            _section = section;
            _choice.OpenChoices = Open;
            _horizontal = AddChoice(Orientation.Horizontal);
            _vertical = AddChoice(Orientation.Vertical);
            _default = AddDefaultChoice(_choice, "Default orientation", () => Choose(null));
            Controls.Add(new Label { Text = "Orientation" });
            Controls.Add(_choice);
            Controls.Add(_host);
            section.Controls.Add(this);
            Show(Read());
            ShowHost(HostDirection);
        }

        private bool IsCurrent => _session.IsInspectorControlCurrent(_target, this, _section);
        private Orientation? HostDirection => (_target as Separator)?.HostOrientation;
        internal bool NeedsRefresh => IsCurrent && (_shown != Read() || _shownHost != HostDirection);

        private Basis Read() => new((Orientation)_entry.Read(_target)!, _entry.TryReadDeclared(_target, out _), _target.Attachment);

        private MenuItem AddChoice(Orientation value)
        {
            var item = new MenuItem(value.ToString()) { Name = "OrientationChoice" + value };
            item.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        internal void Refresh()
        {
            if (!IsCurrent) { return; }
            var current = Read();
            if (_shown != current) { Show(current); }
            var host = HostDirection;
            if (_shownHost != host) { ShowHost(host); }
        }

        private void Show(Basis basis)
        {
            _shown = basis;
            _revision++;
            _choice.Text = $"{basis.Value} ({(basis.Declared ? "Explicit" : "Default")})";
            _default.Checked = !basis.Declared;
            _horizontal.Checked = basis.Declared && basis.Value == Orientation.Horizontal;
            _vertical.Checked = basis.Declared && basis.Value == Orientation.Vertical;
        }

        private void ShowHost(Orientation? host)
        {
            _shownHost = host;
            _host.Text = host switch
            {
                Orientation.Vertical => "Toolbar draws Vertical",
                Orientation.Horizontal => "Menu draws Horizontal",
                _ => string.Empty,
            };
            _host.Visible = host.HasValue;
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

        private ValueTask Choose(Orientation? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }

            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live Orientation changed. Open the choices again.");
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
            _ = _session.EditValue(_target, _member, _entry, this, _section, ShowError, change);
            Refresh();
            return default;
        }

        private bool CanEdit() => _session.CanEdit(_target, this, _section, ShowError, _member);
        private void ShowError(string message) => _session._status.Text = message;
        private readonly record struct Basis(Orientation Value, bool Declared, int Attachment);
        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
