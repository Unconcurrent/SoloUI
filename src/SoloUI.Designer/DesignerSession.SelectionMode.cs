using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _selectionModeMember =
        ItemView.DesignInfo.Members.Single(static member => member.Name == nameof(ItemView.SelectionMode));
    private SelectionModeRow? _selectionModeRow;

    private bool TryAddSelectionModeRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _selectionModeMember) || !_catalog.UsesStockSelectionModeEditor ||
            owner is not ItemView view)
        {
            return false;
        }
        _selectionModeRow = new(this, view, entry, section);
        return true;
    }

    private void OnInspectorSelectionModeChanged(ItemView view) => _selectionModeRow?.RefreshTarget(view);

    private static bool CheckSelectionModeAttachment(ItemView? view, int? attachment, Action<string> showError)
    {
        if (view?.Attachment == attachment) { return true; }
        showError(_retiredObjectMessage);
        return false;
    }

    private static void ChangeSelectionMode(ItemView view, IDesignValue entry, SelectionMode? next)
    {
        int attachment = view.Attachment;
        var declared = entry.TryReadDeclared(view, out var value) ? (SelectionMode?)value : null;
        int revision = view.SelectionModeRevision + (declared == next ? 0 : 1);
        if (next is { } mode) { entry.SetValue(view, mode); }
        else { entry.Reset(view); }

        // Narrowing can invoke application handlers before the declaration is recorded.
        if (view.Attachment != attachment) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (view.SelectionModeRevision != revision)
        {
            throw new StaleHistoryException("The application changed SelectionMode during the edit.");
        }
    }

    private sealed class SelectionModeRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly ItemView _view;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertySelectionMode", HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Name = "SelectionModeError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (SelectionMode Mode, MenuItem Command)[] _commands;
        private readonly MenuItem _defaultChoice;
        private OpenChoice? _opened;

        internal SelectionModeRow(DesignerSession session, ItemView view, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _view = view;
            _entry = entry;
            _section = section;
            _attachment = view.Attachment;
            _choice.OpenChoices = Open;
            _commands = Enum.GetValues<SelectionMode>().Select(mode => (mode, AddChoice(mode))).ToArray();

            _defaultChoice = AddDefaultChoice(_choice, "Default", () => Choose(null));
            Controls.Add(new Label { Text = "Selection mode" });
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            Refresh();
        }

        internal void RefreshTarget(ItemView view)
        {
            if (ReferenceEquals(view, _view)) { Refresh(); }
        }

        private void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_view, this, _section)) { return; }
            var mode = _view.SelectionMode;
            bool declared = _entry.TryReadDeclared(_view, out _);
            _choice.Text = declared ? mode.ToString() : "One (default)";
            foreach (var (value, command) in _commands) { command.Checked = declared && mode == value; }
            _defaultChoice.Checked = !declared;
        }

        private MenuItem AddChoice(SelectionMode mode)
        {
            var item = new MenuItem(mode.ToString()) { Name = "SelectionModeChoice" + mode };
            item.Click += (_, _) => Choose(mode);
            _choice.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            Refresh();
            int revision = _view.SelectionModeRevision;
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

        private ValueTask Choose(SelectionMode? mode)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }

            if (expected.Revision != _view.SelectionModeRevision)
            {
                ShowError("The live SelectionMode changed. Open the choices again.");
                return default;
            }
            return Commit(mode);
        }

        private ValueTask Commit(SelectionMode? next)
        {
            _ = _session.EditValue(_view, _selectionModeMember, _entry, this, _section, ShowError,
                () => ChangeSelectionMode(_view, _entry, next));
            Refresh();
            return default;
        }

        private bool CanEdit()
        {
            if (!_session.CanEdit(_view, this, _section, ShowError)) { return false; }
            if (_view.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct OpenChoice(Popup Popup, int Revision);
    }
}
