using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _popupAdjustments = PopupMember(nameof(Popup.Adjustments));
    private static readonly DesignMember _popupGrabsInput = PopupMember(nameof(Popup.GrabsInput));
    private readonly List<PopupPolicyRow> _popupPolicyRows = [];
    private Label? _popupPolicyShowing;
    private bool _popupPolicyRefreshQueued;

    private static DesignMember PopupMember(string name) =>
        Popup.DesignInfo.Members.Single(member => member.Name == name);

    private static bool IsPopupPolicyMember(DesignMember member) =>
        ReferenceEquals(member, _popupAdjustments) || ReferenceEquals(member, _popupGrabsInput);

    private bool TryAddPopupPolicyRow(object owner, DesignMember member, IDesignValue entry, StackPanel section)
    {
        if (owner is not Popup popup || !IsPopupPolicyMember(member)) { return false; }
        if (_popupPolicyShowing is null)
        {
            _popupPolicyShowing = new Label { Name = "PopupPolicyShowing", Wrapping = TextWrapping.Wrap };
            section.Controls.Add(_popupPolicyShowing);
        }
        var row = new PopupPolicyRow(this, popup, member, entry, section);
        _popupPolicyRows.Add(row);
        section.Controls.Add(row);
        row.Refresh();
        RefreshPopupPolicyShowing(popup);
        return true;
    }

    private void QueuePopupPolicyRefresh()
    {
        if (_popupPolicyRefreshQueued || _popupPolicyShowing is null) { return; }
        _popupPolicyRefreshQueued = true;
        _showing.Application.Dispatcher.Post(() =>
        {
            _popupPolicyRefreshQueued = false;
            if (!IsActive || _selected is not Popup popup) { return; }
            foreach (var row in _popupPolicyRows) { row.Refresh(); }
            RefreshPopupPolicyShowing(popup);
        });
    }

    private void RefreshPopupPolicyShowing(Popup popup)
    {
        if (_popupPolicyShowing is not { } label) { return; }
        label.Text = popup.OwnerWindow == _original && IsLiveAuthoringOwner(popup) && popup.ReadPolicyPlacement() is { } open
            ? FormatPopupShowing(open)
            : "Popup closed.";
    }

    private static string FormatPopupShowing(Popup.PolicyPlacement showing)
    {
        string keyboard = showing.HoldsKeyboard ? "Keyboard held." : "Keyboard elsewhere.";
        string bounds = showing.ConfirmedBounds is { } rect
            ? FormattableString.Invariant($"Confirmed bounds {rect.X:R}, {rect.Y:R}, {rect.Width:R} × {rect.Height:R}.")
            : "Awaiting placement confirmation.";
        return $"Issued adjustments {showing.Adjustments}. Issued grab {(showing.Grab ? "Yes" : "No")}. {keyboard} {bounds}";
    }

    private static int PopupPolicyRevision(Popup popup, DesignMember member) =>
        ReferenceEquals(member, _popupAdjustments) ? popup.AdjustmentsRevision : popup.GrabsInputRevision;

    private static void ChangePopupPolicy(Popup popup, DesignMember member, IDesignValue entry, object? request)
    {
        int attachment = popup.Attachment;
        var owner = popup.OwnerWindow;
        object expected = request ?? (ReferenceEquals(member, _popupAdjustments) ? (object)Popup.DefaultAdjustments : true);
        int revision = PopupPolicyRevision(popup, member) + (Equals(entry.Read(popup), expected) ? 0 : 1);
        if (request is null) { entry.Reset(popup); }
        else { entry.SetValue(popup, request); }
        if (popup.Attachment != attachment || popup.OwnerWindow != owner) { throw new StaleHistoryException(_retiredObjectMessage); }
        if (PopupPolicyRevision(popup, member) != revision || !Equals(entry.Read(popup), expected))
        {
            throw new StaleHistoryException("The application changed the popup request during the edit.");
        }
    }

    private sealed class PopupPolicyRow : StackPanel
    {
        private readonly DesignerSession _session;
        private readonly Popup _popup;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly Label _live = new();
        private readonly Label _saved = new() { Visible = false };
        private readonly Label _error = new() { Visible = false, Wrapping = TextWrapping.Wrap };
        private readonly InspectorValueMode? _mode;
        private readonly (PopupAdjustments Flag, CheckBox Box)[]? _flags;
        private InspectorChoiceField? _choice;
        private MenuItem? _grab;
        private MenuItem? _noGrab;
        private MenuItem? _defaultGrab;
        private OpenGrabChoice? _opened;
        private StackPanel? _registeredSlot;
        private PropertyEditor? _registered;
        private Basis _basis;
        private bool _dirty;
        private bool _presentingFlags;
        private int _request;

        internal PopupPolicyRow(DesignerSession session, Popup popup, DesignMember member, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _popup = popup;
            _member = member;
            _entry = entry;
            _section = section;
            _attachment = popup.Attachment;
            _basis = Read();
            _live.Name = "Request" + member.Name;
            _saved.Name = "Saved" + member.Name;
            _error.Name = member.Name + "Error";
            bool adjustments = ReferenceEquals(member, _popupAdjustments);
            Controls.Add(new Label { Text = adjustments ? "Adjustments for next opening" : "Grab input on next opening" });
            if (adjustments && session._catalog.UsesStockPopupAdjustmentsEditor)
            {
                _flags = [AddFlag(PopupAdjustments.Flip), AddFlag(PopupAdjustments.Slide), AddFlag(PopupAdjustments.Resize)];
                PresentFlags(popup.Adjustments);
                _mode = new(member.Name, "Default") { Change = ChangeMode };
                Controls.Add(_mode);
            }
            else if (!adjustments && session._catalog.UsesStockBooleanEditor) { AddGrabChoices(); }
            else
            {
                _registeredSlot = new StackPanel();
                Controls.Add(_registeredSlot);
                _mode = new(member.Name, "Default") { Change = ChangeMode };
                Controls.Add(_mode);
                AddRegistered();
            }
            Controls.Add(_live);
            Controls.Add(_saved);
            Controls.Add(_error);
        }

        private (PopupAdjustments, CheckBox) AddFlag(PopupAdjustments flag)
        {
            var box = new CheckBox { Name = "Adjust" + flag, Text = flag.ToString() };
            box.CheckedChanged += (_, _) =>
            {
                if (_presentingFlags) { return default; }
                _dirty = true;
                return ApplyFlags();
            };
            Controls.Add(box);
            return (flag, box);
        }

        private void PresentFlags(PopupAdjustments request)
        {
            if (_flags is null) { return; }
            _presentingFlags = true;
            foreach (var (flag, box) in _flags) { box.IsChecked = (request & flag) != 0; }
            _presentingFlags = false;
        }

        private ValueTask ApplyFlags()
        {
            if (_flags is null || !Admit(ShowError)) { return default; }
            PopupAdjustments request = PopupAdjustments.None;
            foreach (var (flag, box) in _flags)
            {
                if (box.IsChecked == true) { request |= flag; }
            }
            if (Commit(request, ShowError)) { _dirty = false; }
            return default;
        }

        private void AddGrabChoices()
        {
            _choice = new InspectorChoiceField
            {
                Name = "PropertyGrabsInput",
                HorizontalAlignment = Alignment.Start,
                OpenChoices = OpenGrab,
            };
            _grab = new MenuItem("Grab on open");
            _noGrab = new MenuItem("Open without grab");
            _grab.Click += (_, _) => ChooseGrab(true);
            _noGrab.Click += (_, _) => ChooseGrab(false);
            _choice.Choices.Controls.Add(_grab);
            _choice.Choices.Controls.Add(_noGrab);
            _defaultGrab = AddDefaultChoice(_choice, "Default", () => ChooseGrab(null));
            Controls.Add(_choice);
        }

        private ValueTask OpenGrab(InvocationContext invocation)
        {
            if (_choice is not { } choice || choice.Choices.IsOpen || !CanEdit(ShowError)) { return default; }
            Refresh();
            var basis = Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(choice.Choices, choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = new(popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (_opened?.Popup == popup) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask ChooseGrab(bool? grab)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } current || _choice?.Choices.ShowingPopup != current.Popup ||
                !CanEdit(ShowError)) { return default; }
            if (current.Basis != Read()) { ShowError("The live grab request changed. Open the choices again."); }
            else { _ = Commit(grab, ShowError); }
            return default;
        }

        private void AddRegistered()
        {
            if (_registeredSlot is not { } slot) { return; }
            _registered = null;
            foreach (var child in slot.Controls.ToArray())
            {
                slot.Controls.Remove(child);
                child.Dispose();
            }
            try { _registered = _session.CreatePropertyEditor(_member, _entry, _entry.Read(_popup), multiline: false); }
            catch (ArgumentException failure) { ShowError(failure.Message); }
            if (_registered is not { } editor) { return; }
            editor.Control.Name = "Property" + _member.Name;
            slot.Controls.Add(editor.Control);
            _session.TrackPropertyDraft(editor, () => ApplyRegistered(editor));
            _session.BindInspectorCompletion(editor.Control, () => ApplyRegistered(editor), () => !editor.Control.IsDisposed);
        }

        private ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int submitted = ++_request;
            void Error(string message) => editor.ErrorText = message;
            return _session.ApplyGuardedDraftAsync(editor, () => submitted == _request && Admit(Error),
                value => CommitRegistered(value, Error), () => editor.Accept(_entry, _popup));
        }

        private bool CommitRegistered(object? request, Action<string> error)
        {
            if (request is null) { error("Choose a popup policy value."); return false; }
            return Commit(request, error);
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return _flags is not null ? ApplyFlags() : _registered is { } editor ? ApplyRegistered(editor) : default; }
            _request++;
            if (Commit(null, ShowError))
            {
                _dirty = false;
                PresentFlags(_popup.Adjustments);
                AddRegistered();
            }
            return default;
        }

        private bool Admit(Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            var current = Read();
            if (_basis == current) { return true; }
            _basis = current;
            showError("The live popup request changed. Review the current setting and choose again.");
            return false;
        }

        private bool CanEdit(Action<string> showError)
        {
            if (!_session.CanEdit(_popup, this, _section, showError, _member)) { return false; }
            if (_popup.Attachment == _attachment && _popup.OwnerWindow == _session._original) { return true; }
            showError(_retiredObjectMessage);
            return false;
        }

        private bool Commit(object? request, Action<string> showError)
        {
            if (!CanEdit(showError)) { return false; }
            bool accepted = _session.EditValue(_popup, _member, _entry, this, _section, showError,
                () => ChangePopupPolicy(_popup, _member, _entry, request), ownerAttachment: _attachment);
            if (accepted) { _basis = Read(); }
            Refresh();
            return accepted;
        }

        internal void Refresh()
        {
            if (!_session.IsInspectorControlCurrent(_popup, this, _section) || _popup.Attachment != _attachment) { return; }
            var current = Read();
            _mode?.Observe(current.Declared);
            _live.Text = (current.Declared ? "Explicit " : "Default ") + Format(current.Request);
            _saved.Visible = !Equals(current.Declared ? current.Request : null, current.Saved);
            if (_saved.Visible) { _saved.Text = "Saved " + Format(current.Saved); }
            if (_choice is not null)
            {
                _choice.Text = _popup.GrabsInput ? "Grab on open" : "Open without grab";
                _grab!.Checked = current.Declared && _popup.GrabsInput;
                _noGrab!.Checked = current.Declared && !_popup.GrabsInput;
                _defaultGrab!.Checked = !current.Declared;
            }
            if (_flags is not null && !_dirty)
            {
                _basis = current;
                PresentFlags(_popup.Adjustments);
            }
        }

        private Basis Read() => new(_entry.Read(_popup), _entry.TryReadDeclared(_popup, out _),
            _session._document.Declaration(_popup, _member)?.Value, PopupPolicyRevision(_popup, _member));

        private static string Format(object? value) => value switch
        {
            bool grab => grab ? "grab on open" : "open without grab",
            PopupAdjustments flags => flags.ToString(),
            _ => "default",
        };

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.Visible = message.Length != 0;
        }

        private readonly record struct Basis(object? Request, bool Declared, object? Saved, int Revision);
        private readonly record struct OpenGrabChoice(Popup Popup, Basis Basis);
    }
}
