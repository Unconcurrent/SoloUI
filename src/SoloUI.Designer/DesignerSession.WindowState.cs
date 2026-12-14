using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Platform;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _windowStateMember =
        Window.DesignInfo.Members.Single(member => member.Name == nameof(Window.State));
    private WindowStateRow? _windowStateRow;

    private bool TryAddWindowStateRow(object instance, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (!ReferenceEquals(member, _windowStateMember) || !ReferenceEquals(instance, _original) ||
            _showing.Surface is not { } surface) { return false; }
        try
        {
            var editor = _catalog.UsesStockWindowStateEditor ? null :
                _catalog.CreateEditor(entry.ValueType, LiveWindowRequest(_original) ?? WindowState.Normal, false);
            _windowStateRow = new(this, entry, section, surface, editor);
        }
        catch (ArgumentException failure)
        {
            section.Controls.Add(new Label { Text = member.Name + ": " + failure.Message });
        }
        return true;
    }

    private void RefreshWindowState() => _windowStateRow?.Refresh();

    private static WindowState? LiveWindowRequest(Window window) =>
        window.TryGetRequestedState(out var request) ? request : null;

    private RequestState ReadWindowRequest() =>
        new(LiveWindowRequest(_original), _document.Declaration(_original, _windowStateMember)?.Value as WindowState?);

    private bool CurrentWindowShowing(IPlatformWindow surface, int attachment) =>
        IsActive && ReferenceEquals(_original.Host, _showing) && ReferenceEquals(_showing.Surface, surface) &&
        !_showing.IsRetiring && _original.Attachment == attachment;

    private void PublishWindowRequest(IDesignValue entry, IPlatformWindow surface, int attachment, RequestBasis expected,
        RequestState desired, Func<bool>? rowCurrent = null)
    {
        long revision = expected.Revision;
        Verify(expected.State);
        // A repeat request can change the native state even when the two declarations are unchanged.
        if (desired.Live is { } value) { entry.SetValue(_original, value); }
        else { entry.Reset(_original); }
        revision++;
        Verify(expected.State with { Live = desired.Live });
        if (expected.State.Saved != desired.Saved)
        {
            var declaration = desired.Saved is { } saved ? new DesignDeclaration(_original, _windowStateMember, saved) : null;
            _document.Restore(_original, _windowStateMember, declaration);
        }
        RefreshWindowState();

        void Verify(RequestState state)
        {
            if (!CurrentWindowShowing(surface, attachment) || rowCurrent?.Invoke() == false)
            {
                throw new StaleHistoryException(_retiredObjectMessage);
            }
            if (_original.DesignStateRequestRevision != revision || ReadWindowRequest() != state)
            {
                throw new StaleHistoryException("The application changed the window state request during the edit.");
            }
        }
    }

    private readonly record struct RequestState(WindowState? Live, WindowState? Saved);
    private readonly record struct RequestBasis(RequestState State, long Revision);

    private sealed class WindowStateRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly IPlatformWindow _surface;
        private readonly int _attachment;
        private readonly PropertyEditor? _editor;
        private readonly InspectorChoiceField? _choice;
        private readonly MenuItem? _defaultChoice;
        private readonly InspectorValueMode? _mode;
        private readonly (WindowState Value, MenuItem Command)[] _choices = [];
        private readonly Label _requests = new() { Name = "WindowStateRequests", Wrapping = TextWrapping.Wrap };
        private readonly Label _confirmed = new() { Name = "WindowStateConfirmed" };
        private RequestBasis _accepted;
        private OpenChoice? _opened;
        private int _request;

        private Window Owner => _session._original;
        private bool IsCurrent() => _session.IsInspectorControlCurrent(Owner, this, _section) &&
            _session.CurrentWindowShowing(_surface, _attachment);
        private RequestBasis Read() => new(_session.ReadWindowRequest(), Owner.DesignStateRequestRevision);

        internal WindowStateRow(DesignerSession session, IDesignValue entry, StackPanel section, IPlatformWindow surface,
            PropertyEditor? editor)
        {
            _session = session;
            _entry = entry;
            _section = section;
            _surface = surface;
            _attachment = Owner.Attachment;
            _editor = editor;
            _accepted = Read();
            Controls.Add(new Label { Text = "State request" });
            Controls.Add(_requests);
            Controls.Add(_confirmed);
            if (editor is null)
            {
                _choice = new() { Name = "PropertyState", HorizontalAlignment = Alignment.Start, OpenChoices = Open };
                _choices = Enum.GetValues<WindowState>().Select(value => (value, AddChoice(value))).ToArray();
                _defaultChoice = AddDefaultChoice(_choice, "No request", () => Choose(null));
                Controls.Add(_choice);
            }
            else
            {
                editor.Control.Name = "PropertyState";
                session.BindInspectorCompletion(editor.Control, Apply, IsCurrent, () => { _request++; Accept(); });
                Controls.Add(editor.Control);
                _mode = new("State", "No request") { Change = ChangeMode };
                Controls.Add(_mode);
            }
            section.Controls.Add(this);
            if (editor is not null) { session.TrackPropertyDraft(editor, Apply); }
            Refresh();
        }

        internal void Refresh()
        {
            if (!IsCurrent()) { return; }
            var state = _session.ReadWindowRequest();
            _mode?.Observe(state.Live.HasValue);
            if (_defaultChoice is { } item) { item.Checked = state.Live is null; }
            _requests.Text = $"Live request: {Describe(state.Live)} · Saved startup: {Describe(state.Saved)}";
            var showing = _session._showing;
            _confirmed.Text = showing.IsConfigured ? "Confirmed: " + Caption(showing.Configuration.State) : "Awaiting confirmation";
            if (_choice is not null)
            {
                _choice.Text = Describe(state.Live);
                foreach (var (value, command) in _choices) { command.Checked = value == state.Live; }
            }
        }

        private static string Describe(WindowState? value) => value is { } request ? Caption(request) : "No request";
        private static string Caption(WindowState value) => value == WindowState.FullScreen ? "Full screen" : value.ToString();

        private MenuItem AddChoice(WindowState value)
        {
            var item = new MenuItem(Caption(value)) { Name = "WindowStateChoice" + value };
            item.Click += (_, _) => Choose(value);
            _choice!.Choices.Controls.Add(item);
            return item;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (!IsCurrent() || _choice!.Choices.IsOpen) { return default; }
            Refresh();
            var basis = Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(WindowState? value)
        {
            var opened = _opened;
            _opened = null;
            if (opened is { Popup.IsOpen: true } selected && ReferenceEquals(_choice!.Choices.ShowingPopup, selected.Popup) &&
                Admit(selected.Basis))
            {
                _ = Commit(selected.Basis, value);
            }
            return default;
        }

        private ValueTask Apply()
        {
            var basis = _accepted;
            int request = ++_request;
            return _session.ApplyGuardedDraftAsync(_editor!, () => request == _request && Admit(basis),
                value => value is WindowState state && Commit(basis, state), Accept);
        }

        private bool Admit(RequestBasis expected)
        {
            if (!IsCurrent()) { return false; }
            var current = Read();
            if (current == expected) { return true; }
            _accepted = current;
            ShowError("The live or saved request changed. Review the choice before applying again.");
            return false;
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            _request++;
            if (IsCurrent() && Commit(Read(), null)) { Accept(); }
            return default;
        }

        private void Accept()
        {
            _accepted = Read();
            _editor?.ResetDraft(_accepted.State.Live ?? WindowState.Normal);
        }

        private bool Commit(RequestBasis basis, WindowState? value)
        {
            try
            {
                var desired = new RequestState(value, value);
                _session.PublishWindowRequest(_entry, _surface, _attachment, basis, desired, IsCurrent);
                if (basis.State != desired)
                {
                    var entry = _entry;
                    var surface = _surface;
                    int attachment = _attachment;
                    _session.RecordEdit(session => session.ReplayWindowRequest(entry, surface, attachment, desired, basis.State),
                        session => session.ReplayWindowRequest(entry, surface, attachment, basis.State, desired));
                }
                ShowError(string.Empty);
                return true;
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidOperationException)
            {
                if (IsCurrent()) { ShowError(failure.Message); }
                return false;
            }
        }

        private void ShowError(string message)
        {
            if (_editor is not null) { _editor.ErrorText = message; }
            else { _session._status.Text = message; }
        }

        private readonly record struct OpenChoice(Popup Popup, RequestBasis Basis);
    }

    private void ReplayWindowRequest(IDesignValue entry, IPlatformWindow surface, int attachment, RequestState expected,
        RequestState desired) =>
        PublishWindowRequest(entry, surface, attachment, new(expected, _original.DesignStateRequestRevision), desired);
}
