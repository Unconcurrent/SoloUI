using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly Alignment[] _textAlignments = [Alignment.Start, Alignment.Center, Alignment.End];
    private static readonly TextTrimming[] _textTrimming = [TextTrimming.None, TextTrimming.CharacterEllipsis];
    private static readonly TextWrapping[] _textWrapping = [TextWrapping.NoWrap, TextWrapping.Wrap];
    private readonly List<ILabelTextChoiceRow> _labelTextRows = [];

    private bool TryAddLabelTextLayoutRow(object owner, DesignMember member, StackPanel section)
    {
        if (owner is not Label label || !Label.DesignInfo.Members.Contains(member)) { return false; }
        return member switch
        {
            DesignValue<Label, Alignment> pair when _catalog.UsesStockAlignmentEditor &&
                pair.Name is nameof(Label.HorizontalTextAlignment) or nameof(Label.VerticalTextAlignment) =>
                AddLabelTextChoice(label, pair, section, _textAlignments),
            DesignValue<Label, TextTrimming> trim when trim.Name == nameof(Label.Trimming) && _catalog.UsesStockTextTrimmingEditor =>
                AddLabelTextChoice(label, trim, section, _textTrimming),
            DesignValue<Label, TextWrapping> wrap when wrap.Name == nameof(Label.Wrapping) && _catalog.UsesStockTextWrappingEditor =>
                AddLabelTextChoice(label, wrap, section, _textWrapping),
            _ => false,
        };
    }

    private bool AddLabelTextChoice<T>(Label owner, DesignValue<Label, T> member, StackPanel section, T[] choices)
        where T : struct, Enum
    {
        var row = new LabelTextChoiceRow<T>(this, owner, member, section, choices);
        _labelTextRows.Add(row);
        section.Controls.Add(row);
        return true;
    }

    private void OnInspectorLabelTextLayoutChanged(Label owner, string member)
    {
        foreach (var row in _labelTextRows) { row.RefreshOwner(owner, member); }
    }

    private interface ILabelTextChoiceRow
    {
        void RefreshOwner(Label owner, string member);
    }

    private sealed class LabelTextChoiceRow<T> : StackPanel, ILabelTextChoiceRow where T : struct, Enum
    {
        private readonly DesignerSession _session;
        private readonly Label _owner;
        private readonly DesignValue<Label, T> _member;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (T Value, MenuItem Command)[] _choices;
        private readonly MenuItem _defaultChoice;
        private Basis _shown;
        private long _revision;
        private OpenChoice? _opened;

        internal LabelTextChoiceRow(DesignerSession session, Label owner, DesignValue<Label, T> member, StackPanel section, T[] choices)
        {
            _session = session;
            _owner = owner;
            _member = member;
            _section = section;
            _attachment = owner.Attachment;
            _choice.Name = "Property" + member.Name;
            _error.Name = member.Name + "Error";
            _choice.OpenChoices = Open;
            _choices = choices.Select(value => (value, AddChoice(value))).ToArray();
            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            string heading = member.Name switch
            {
                nameof(Label.HorizontalTextAlignment) => "Horizontal text alignment",
                nameof(Label.VerticalTextAlignment) => "Vertical text alignment",
                _ => member.Name,
            };
            Controls.Add(new Label { Text = heading });
            Controls.Add(_choice);
            Controls.Add(_error);
            Show(Read());
        }

        public void RefreshOwner(Label owner, string member)
        {
            if (ReferenceEquals(owner, _owner) && member == _member.Name && _owner.Attachment == _attachment &&
                _session.IsInspectorControlCurrent(_owner, this, _section))
            {
                Refresh();
            }
        }

        private Basis Read() => new(_member.Get(_owner), _member.TryGetDeclaredValue(_owner, out T declared) ? declared : null);

        private void Refresh()
        {
            var current = Read();
            if (current != _shown) { Show(current); }
        }

        private void Show(Basis basis)
        {
            _shown = basis;
            _revision++;
            _choice.Text = (basis.Declared.HasValue ? "Explicit: " : "Default: ") + basis.Live;
            foreach (var (value, command) in _choices)
            {
                command.Checked = basis.Declared is { } declared && EqualityComparer<T>.Default.Equals(value, declared);
            }
            _defaultChoice.Checked = !basis.Declared.HasValue;
        }

        private MenuItem AddChoice(T value)
        {
            var command = new MenuItem(value.ToString()) { Name = _member.Name + "Choice" + value };
            command.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(command);
            return command;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            long revision = _revision;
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

        private ValueTask Choose(T? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            Refresh();
            if (expected.Revision != _revision)
            {
                ShowError("The live text option changed. Open the choices again.");
                return default;
            }
            return value is T explicitValue ? Commit(() => _member.Set(_owner, explicitValue)) : Commit(() => _member.Reset(_owner));
        }

        private ValueTask Commit(Action change)
        {
            _ = _session.EditValue(_owner, _member, _member, this, _section, ShowError, change, ownerAttachment: _attachment);
            return default;
        }

        private bool CanEdit()
        {
            if (!_session.CanEdit(_owner, this, _section, ShowError, _member)) { return false; }
            if (_owner.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Basis(T Live, T? Declared);
        private readonly record struct OpenChoice(Popup Popup, long Revision);
    }
}
