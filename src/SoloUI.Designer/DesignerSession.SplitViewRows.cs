using System.Globalization;
using SoloUI.Controls;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private sealed class FixedPaneRow : StackPanel, ISplitViewRow
    {
        private readonly DesignerSession _session;
        private readonly SplitView _split;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly InspectorChoiceField _choice = new() { Name = "PropertyFixedPane", HorizontalAlignment = Alignment.Start };
        private readonly Label _error = new() { Name = "FixedPaneError", Wrapping = TextWrapping.Wrap, Visible = false };
        private readonly (FixedPane Value, MenuItem Command)[] _choices;
        private readonly MenuItem _defaultChoice;
        private (Popup Popup, SplitBasis Basis)? _opened;

        internal FixedPaneRow(DesignerSession session, SplitView split, IDesignValue entry, StackPanel section)
        {
            _session = session;
            _split = split;
            _entry = entry;
            _section = section;
            _attachment = split.Attachment;
            _choice.OpenChoices = Open;
            _choices = Enum.GetValues<FixedPane>().Select(value => (value, AddChoice(value))).ToArray();
            _defaultChoice = AddDefaultChoice(_choice, "Default (first pane)", () => Choose(null));
            Controls.Add(new Label { Text = "Fixed pane on resize" });
            Controls.Add(_choice);
            Controls.Add(_error);
            section.Controls.Add(this);
            RefreshOwner(split);
        }

        public void RefreshOwner(SplitView split)
        {
            if (!ReferenceEquals(split, _split) || _split.Attachment != _attachment ||
                !_session.IsInspectorControlCurrent(_split, this, _section)) { return; }
            var saved = Read().Saved?.Value is FixedPane pane ? pane : FixedPane.First;
            _choice.Text = _split.FixedPane == saved ? NameFor(saved) : $"Live: {NameFor(_split.FixedPane)} · Saved: {NameFor(saved)}";
            bool declared = _entry.TryReadDeclared(_split, out _);
            foreach (var (value, command) in _choices) { command.Checked = declared && value == _split.FixedPane; }
            _defaultChoice.Checked = !declared;
        }

        private static string NameFor(FixedPane pane) => pane.ToString();

        private SplitBasis Read() => _session.ReadSplitBasis(_split, _splitFixedPaneMember, position: false);

        private bool CanEdit()
        {
            if (!_session.CanEdit(_split, this, _section, ShowError, _splitFixedPaneMember)) { return false; }
            if (_split.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private MenuItem AddChoice(FixedPane value)
        {
            var command = new MenuItem(NameFor(value));
            command.Click += (_, _) => Choose(value);
            _choice.Choices.Controls.Add(command);
            return command;
        }

        private ValueTask Open(InvocationContext invocation)
        {
            if (_choice.Choices.IsOpen || !CanEdit()) { return default; }
            var basis = Read();
            bool keyboard = invocation.Kind is InvocationKind.Key or InvocationKind.Shortcut;
            var result = OpenInspectorChoices(_choice.Choices, _choice, keyboard, invocation);
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_choice.Choices.ShowingPopup is { IsOpen: true } popup)
            {
                _opened = (popup, basis);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_opened?.Popup, popup)) { _opened = null; }
                    return default;
                };
            }
            return default;
        }

        private ValueTask Choose(FixedPane? pane)
        {
            var opened = _opened;
            _opened = null;
            if (opened is not { Popup.IsOpen: true } expected ||
                !ReferenceEquals(_choice.Choices.ShowingPopup, expected.Popup) || !CanEdit()) { return default; }
            if (Read() != expected.Basis)
            {
                ShowError("The fixed pane changed. Open the choices again.");
                return default;
            }
            Commit(pane);
            return default;
        }

        private void Commit(FixedPane? pane) => _session.EditSplitPolicy(_split, _entry, this, _section, ShowError, pane, _attachment);

        private void ShowError(string error)
        {
            _error.Text = error;
            _error.Visible = error.Length != 0;
        }
    }

    private sealed class SplitDraftRow : StackPanel, ISplitViewRow
    {
        private readonly DesignerSession _session;
        private readonly SplitView _split;
        private readonly DesignMember _member;
        private readonly IDesignValue _entry;
        private readonly StackPanel _section;
        private readonly int _attachment;
        private readonly bool _position;
        private readonly PropertyEditor? _registered;
        private readonly NumericBox? _stock;
        private readonly InspectorValueMode _mode;
        private readonly Label _state = new() { Wrapping = TextWrapping.Wrap };
        private SplitBasis _basis;
        private string _clean = string.Empty;
        private int _request;
        private bool _committing;

        internal SplitDraftRow(DesignerSession session, SplitView split, DesignMember member, IDesignValue entry, StackPanel section,
            bool position, PropertyEditor? registered)
        {
            _session = session;
            _split = split;
            _member = member;
            _entry = entry;
            _section = section;
            _attachment = split.Attachment;
            _position = position;
            _registered = registered;
            var editor = registered?.Control ?? (_stock = new NumericBox(Step));
            editor.Name = "Property" + member.Name;
            session.BindInspectorCompletion(editor, Apply, IsCurrent, Cancel, dirty: () => _stock is { } stock && stock.Text != _clean);
            _state.Name = "SplitState" + member.Name;
            _mode = new(member.Name, position ? "Automatic position" : "Default (first pane)") { Change = ChangeMode };
            Controls.Add(new Label { Text = position ? "Splitter position (logical units)" : "Fixed pane on resize" });
            Controls.Add(_state);
            Controls.Add(editor);
            Controls.Add(_mode);
            section.Controls.Add(this);
            AcceptCurrent();
            if (registered is not null) { session.TrackPropertyDraft(registered, Apply); }
        }

        private SplitBasis Read() => _session.ReadSplitBasis(_split, _member, _position);

        private bool IsCurrent() => _session.IsInspectorControlCurrent(_split, this, _section);

        public void RefreshOwner(SplitView split)
        {
            if (!ReferenceEquals(split, _split) || _committing || !IsCurrent() || _split.Attachment != _attachment) { return; }
            if (_stock is not null && _stock.Text == _clean) { AcceptCurrent(keepEquivalent: true); }
            else { ShowState(); }
        }

        private bool CanEdit()
        {
            if (_committing || !_session.CanEdit(_split, this, _section, ShowError, _member)) { return false; }
            if (_split.Attachment == _attachment) { return true; }
            ShowError(_retiredObjectMessage);
            return false;
        }

        private void Cancel()
        {
            if (!CanEdit()) { return; }
            _request++;
            AcceptCurrent();
            _registered?.Accept(_entry, _split);
            ShowError(string.Empty);
        }

        private ValueTask Apply()
        {
            if (!CanEdit() || !Admit()) { return default; }
            if (_registered is { } registered) { return ApplyRegistered(registered); }
            if (ReadNumber(_stock!.Text, out float value)) { Commit(value); }
            else { ShowError("Enter a representable finite number or choose Automatic position."); }
            return default;
        }

        private ValueTask ChangeMode(bool useDefault)
        {
            if (!useDefault) { return Apply(); }
            if (!CanEdit()) { return default; }
            _request++;
            Commit(null);
            return default;
        }

        private bool Admit()
        {
            var current = Read();
            if (current == _basis) { return true; }
            _basis = current;
            ShowState();
            ShowError("The live or saved splitter setting changed. Review the draft and press Enter again.");
            return false;
        }

        private async ValueTask ApplyRegistered(PropertyEditor editor)
        {
            int request = ++_request;
            var basis = _basis;
            using var watch = new DraftWatch(editor.Control, editor.DraftRevision);
            _session._pendingDrafts.Add(watch);
            Result<object?, Exception> result;
            bool pending;
            try
            {
                var commit = editor.CommitAsync();
                pending = !commit.IsCompleted;
                result = await commit;
            }
            finally { _session.EndPendingInspectorDraft(watch); }
            if (request != _request || !CanEdit()) { return; }
            bool sameDraft = !pending || watch.IsCurrent;
            if (request != _request || !CanEdit() || !Admit() || basis != _basis) { return; }
            if (!sameDraft) { ShowError("The draft changed while the edit was pending."); return; }
            if (!result.IsSuccess) { ShowError(result.Error.Message); }
            else if (_position ? result.Value is float : result.Value is FixedPane) { Commit(result.Value); }
            else { ShowError("The registered editor returned an incompatible value."); }
        }

        private bool Commit(object? value)
        {
            _committing = true;
            bool accepted;
            try
            {
                accepted = _position
                    ? _session.EditSplitPosition(_split, (float?)value, _attachment, IsCurrent, ShowError)
                    : _session.EditSplitPolicy(_split, _entry, this, _section, ShowError, (FixedPane?)value, _attachment);
            }
            finally { _committing = false; }
            if (!IsCurrent() || _split.Attachment != _attachment) { return false; }
            if (accepted)
            {
                AcceptCurrent(keepEquivalent: value is not null);
                _registered?.Accept(_entry, _split);
            }
            else
            {
                _basis = Read();
                ShowState();
            }
            return accepted;
        }

        private void AcceptCurrent(bool keepEquivalent = false)
        {
            _basis = Read();
            if (_stock is not null)
            {
                var raw = _split.ReadDesignSplitter().Declaration;
                _clean = InspectorDraftText.Accept(_stock, raw is float value ? Format(value) : string.Empty,
                    keepEquivalent && raw.HasValue && ReadNumber(_stock.Text, out float draft) && draft == raw);
            }
            ShowState();
        }

        private void ShowState()
        {
            _mode.Observe(_entry.TryReadDeclared(_split, out _));
            var saved = Read().Saved?.Value;
            if (!_position)
            {
                _state.Text = $"Live: {_split.FixedPane} · Saved: {saved ?? FixedPane.First}";
                return;
            }
            var raw = _split.ReadDesignSplitter().Declaration;
            string settled = _split.HasVisibleSplitter ? Format(_split.SplitterPosition) : "Hidden";
            string axis = _split.Orientation == Orientation.Horizontal ? "Width" : "Height";
            _state.Text = $"{axis}: {settled} · Live request: {Describe(raw)}\nSaved request: {Describe(saved as float?)}";
        }

        private static string Describe(float? value) => value is float raw ? Format(raw) : "None";

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static bool ReadNumber(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value) &&
            !text.Contains('\0', StringComparison.Ordinal) && (value != 0 || !HasNonzeroSignificand(text));

        private void Step(NumericBox input, int steps)
        {
            float value = _split.SplitterPosition;
            if (input.Text.Length != 0 && !ReadNumber(input.Text, out value))
            {
                ShowError("Enter a representable finite number.");
                return;
            }
            input.Text = Format(Math.Clamp(value + steps, -float.MaxValue, float.MaxValue));
            ShowError(string.Empty);
        }

        private void ShowError(string error)
        {
            if (_stock is not null) { _stock.ErrorText = error; }
            if (_registered is not null) { _registered.ErrorText = error; }
        }
    }
}
